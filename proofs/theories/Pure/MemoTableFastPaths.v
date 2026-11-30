From stdpp Require Import prelude gmap.
From Stdlib Require Import ZArith.
From Ranvier.Base Require Import Prelude Syntax.
From Ranvier.Pure Require Import ObserverSet SourceList State Edges Marking Engine MemoTable.

Open Scope nat_scope.

(**md # Layer 4 — Fast-Path, Bit-Packing & Weighted-LRU Refinements (`Pure/MemoTableFastPaths.v`)

This module proves the hardware-level fast-path and cache-policy refinements for `MemoTable` (`T19`–`T23`),
and defines the executable deterministic `MemoTable` scenario runner used by `Conformance/Check.v` and
OCaml differential testing (`Extract.v`):

- **`T19` (`clean_resident_get_fast_eq`):** Single-mask `(node.Flags &&& CleanReadyIdleMask) = 0` (`0x33C`)
  plus `(slot.SlotFlags &&& PayloadTagMask) = ResidentTag` (`1`) inline hit path refines full `Get(k)` while
  routing active self/mutual cycles to the slow path (`0` extra instructions on hot hits).
- **`T20` (`packed_slot_flags_bijection`):** Bit-packing `(PayloadTag: 2b, HasStamp: 1b, InPayloadLru: 1b,
  InDormantRing: 1b, Refilling: 1b, PinCount: 24b)` into one Smi-safe `int32` (`0 <= flags < 2^30`) is a
  lossless bijection with `1`-instruction `+64` / `-64` pin/unpin updates.
- **`T21` (`weighted_lru_refines_demonic_eviction`):** Deterministic weighted LRU maintains
  `wlru_total = list_sum (snd <$> wlru_entries) <= wlru_max_weight` (when unpinned) and refines the demonic
  eviction oracle of `Pure/MemoTable.v`.
- **`T22` (`oversized_item_bypass_preserves_cache`, Ruling R5):** Oversized values (`w > max_weight`,
  including `max_weight = 0`) bypass the LRU ring (`SlotEvicted ms` directly), preserving all warm entries
  while refining `[insert_slot; ActEvictPayload k]`.
- **`T23` (`refill_cursor_inplace_hit`):** Deterministic `RefillPayload` on a `Clean` slot hits `SourceList`'s
  in-place cursor on every read, leaving `world_observers` untouched and restoring the exact `EdgeWorld`.
*)

(** ** 1. Bit-packed `SlotFlags` + 24-bit `PinCount` bijection (`T20`) *)

Definition slot_payload_tag (p : slot_payload) : Z :=
  match p with
  | SlotNonValue => 0%Z
  | SlotResident _ _ => 1%Z
  | SlotEvicted _ => 2%Z
  end.

Definition slot_payload_has_stamp (p : slot_payload) : bool :=
  match p with
  | SlotResident _ (Some _) | SlotEvicted (Some _) => true
  | _ => false
  end.

Definition pack_low6 (tag : Z) (has_stamp in_lru in_dormant refilling : bool) : Z :=
  (tag +
   (if has_stamp then 4 else 0) +
   (if in_lru then 8 else 0) +
   (if in_dormant then 16 else 0) +
   (if refilling then 32 else 0))%Z.

Definition pack_slot_flags (tag : Z) (has_stamp in_lru in_dormant refilling : bool) (pins : nat) : Z :=
  (pack_low6 tag has_stamp in_lru in_dormant refilling + 64 * Z.of_nat pins)%Z.

Definition unpack_slot_flags (fl : Z) : Z * bool * bool * bool * bool * nat :=
  let low := Z.modulo fl 64%Z in
  let tag := Z.modulo low 4%Z in
  let has_stamp := Z.eqb (Z.modulo (Z.div low 4%Z) 2%Z) 1%Z in
  let in_lru := Z.eqb (Z.modulo (Z.div low 8%Z) 2%Z) 1%Z in
  let in_dormant := Z.eqb (Z.modulo (Z.div low 16%Z) 2%Z) 1%Z in
  let refilling := Z.eqb (Z.modulo (Z.div low 32%Z) 2%Z) 1%Z in
  let pins := Z.to_nat (Z.div fl 64%Z) in
  (tag, has_stamp, in_lru, in_dormant, refilling, pins).

Definition pin_step_delta : Z := 64%Z.

Lemma pack_low6_bounds tag hs il id0 rf :
  (0 <= tag <= 2)%Z ->
  (0 <= pack_low6 tag hs il id0 rf < 64)%Z.
Proof.
  intros Htag. unfold pack_low6.
  destruct hs, il, id0, rf; lia.
Qed.

(**md
**`T20`: Packing `(tag, has_stamp, in_lru, in_dormant, refilling, pins)` with `0 <= tag <= 2` and `pins < 2^24` fits in a non-negative 30-bit Smi-safe integer (`0 <= flags < 2^30`), round-trips losslessly through `unpack_slot_flags`, tests residency via `(flags mod 4 =? 1)`, and increments/decrements `pins` via `+ 64` / `- 64`.**
*)
Theorem packed_slot_flags_bijection tag hs il id0 rf pins :
  (0 <= tag <= 2)%Z ->
  (Z.of_nat pins < 2 ^ 24)%Z ->
  let fl := pack_slot_flags tag hs il id0 rf pins in
  (0 <= fl < 1073741824)%Z /\
  unpack_slot_flags fl = (tag, hs, il, id0, rf, pins) /\
  (Z.eqb (Z.modulo (Z.modulo fl 64%Z) 4%Z) 1%Z = true <-> tag = 1%Z) /\
  pack_slot_flags tag hs il id0 rf (S pins) = (fl + pin_step_delta)%Z /\
  (0 < pins -> pack_slot_flags tag hs il id0 rf (pred pins) = (fl - pin_step_delta)%Z).
Proof.
  intros Htag Hpins. cbv zeta.
  set (fl := pack_slot_flags tag hs il id0 rf pins).
  pose proof (pack_low6_bounds tag hs il id0 rf Htag) as Hlow.
  assert (Hpow : (2 ^ 24 = 16777216)%Z) by (vm_compute; reflexivity).
  rewrite Hpow in Hpins.
  assert (Hdiv : Z.div fl 64%Z = Z.of_nat pins).
  { subst fl. unfold pack_slot_flags.
    replace (pack_low6 tag hs il id0 rf + 64 * Z.of_nat pins)%Z
      with (pack_low6 tag hs il id0 rf + Z.of_nat pins * 64)%Z by lia.
    rewrite Z.div_add by lia.
    rewrite Z.div_small by exact Hlow. lia. }
  assert (Hmod : Z.modulo fl 64%Z = pack_low6 tag hs il id0 rf).
  { subst fl. unfold pack_slot_flags.
    replace (pack_low6 tag hs il id0 rf + 64 * Z.of_nat pins)%Z
      with (pack_low6 tag hs il id0 rf + Z.of_nat pins * 64)%Z by lia.
    rewrite Z.mod_add by lia.
    apply Z.mod_small, Hlow. }
  split_and!.
  - subst fl. unfold pack_slot_flags. lia.
  - subst fl. unfold pack_slot_flags. lia.
  - unfold unpack_slot_flags; cbv beta zeta. rewrite Hmod, Hdiv, Nat2Z.id.
    assert (Hcases : (tag = 0 \/ tag = 1 \/ tag = 2)%Z) by lia.
    destruct Hcases as [-> | [-> | ->]], hs, il, id0, rf; vm_compute; reflexivity.
  - rewrite Hmod.
    assert (Hcases : (tag = 0 \/ tag = 1 \/ tag = 2)%Z) by lia.
    destruct Hcases as [-> | [-> | ->]], hs, il, id0, rf; vm_compute; split; intros H0; try discriminate; reflexivity.
  - subst fl. unfold pack_slot_flags, pin_step_delta. lia.
  - intros Hpos. subst fl. unfold pack_slot_flags, pin_step_delta. lia.
Qed.

(** ** 2. Hot-hit `Clean + Resident + Idle` single-mask fast path (`T19`) *)

Definition freshness_bits (fr : freshness) : Z :=
  match fr with
  | Clean => 0%Z
  | Check => 4%Z
  | Dirty => 8%Z
  end.

Definition status_bits (st : status) : Z :=
  match st with
  | StNone => 0%Z
  | StPending => 16%Z
  | StError => 32%Z
  | StUninitialized => 48%Z
  end.

Definition pack_memo_node_flags (fr : freshness) (st : status) (act_body act_check : bool) : Z :=
  (freshness_bits fr + status_bits st +
   (if act_body then 256 else 0) +
   (if act_check then 512 else 0))%Z.

(** `0x33C = 0x0C (FreshMask) ||| 0x30 (StatusUnreadyMask) ||| 0x300 (ActiveMask)` *)
Definition clean_ready_idle_mask : Z := 828%Z.

Lemma clean_ready_idle_mask_iff fr st act_body act_check :
  Z.eqb (Z.land (pack_memo_node_flags fr st act_body act_check) clean_ready_idle_mask) 0%Z = true <->
  (fr = Clean /\ st = StNone /\ act_body = false /\ act_check = false).
Proof.
  destruct fr, st, act_body, act_check; vm_compute; split; intros H;
    try discriminate; try (destruct H as (? & ? & ? & ?); discriminate); auto.
Qed.

(** Inline LRU touch on a key list (MRU at head). *)
Definition touch_key {K} `{EqDecision K} (k : K) (xs : list K) : list K :=
  if decide (k ∈ xs) then k :: filter (fun x => k <> x) xs else xs.

(** Fast-path `Get(k)` when the single-mask node check + resident slot tag succeed. *)
Definition mt_get_fast_hit
    (caller : option node_id) (k : val) (s : state) (mt : memotable_state) (lru : list val)
    : option (state * memotable_state * list val * outcome) :=
  if mt_disposed mt then None
  else
    match mt_slots mt !! k with
    | None => None
    | Some sl =>
      match g_nodes s !! sl_node sl, sl_payload sl with
      | Some d, SlotResident v _ =>
        let n_fl := pack_memo_node_flags (n_freshness d) (n_status d)
                      (bool_decide (sl_node sl ∈ g_running s))
                      (bool_decide (sl_node sl ∈ g_checking s)) in
        if Z.eqb (Z.land n_fl clean_ready_idle_mask) 0%Z && negb (sl_refilling sl) then
          let lru' := touch_key k lru in
          match caller with
          | None => Some (s, mt, lru', Ok v)
          | Some c =>
            match sources_add c (sl_node sl) (g_edges s) with
            | Some w' => Some (with_edges w' s, mt, lru', Ok v)
            | None => None
            end
          end
        else None
      | _, _ => None
      end
    end.

(** Full `Get(k)` pipeline on an existing slot: pin -> `update_if_necessary` -> refill if evicted ->
    LRU touch -> track caller -> unpin -> return outcome. *)
Definition mt_get_full_existing
    (fuel : nat) (caller : option node_id) (k : val) (s : state) (mt : memotable_state) (lru : list val)
    : option (state * memotable_state * list val * outcome) :=
  if mt_disposed mt then Some (s, mt, lru, Fail disposed_table_failure)
  else
    match mt_slots mt !! k with
    | None => None
    | Some sl0 =>
      if bool_decide (sl_node sl0 ∈ g_running s) || bool_decide (sl_node sl0 ∈ g_checking s) || sl_refilling sl0 then
        match mt_cycle mt with
        | CycleThrow fid => Some (s, mt, lru, Fail fid)
        | CycleRecover _ => None
        end
      else
        match mt_pin_slot k mt with
        | None => None
        | Some mt1 =>
          match update_if_necessary (S fuel) (sl_node sl0) s with
          | None => None
          | Some (s1, _) =>
            match mt_slots mt1 !! k with
            | None => None
            | Some sl1 =>
              match sl_payload sl1 with
              | SlotResident v _ =>
                let lru' := touch_key k lru in
                match mt_unpin_slot k mt1 with
                | None => None
                | Some mt2 =>
                  match caller with
                  | None => Some (s1, mt2, lru', Ok v)
                  | Some c =>
                    match sources_add c (sl_node sl0) (g_edges s1) with
                    | Some w' => Some (with_edges w' s1, mt2, lru', Ok v)
                    | None => None
                    end
                  end
                end
              | SlotNonValue => None
              | SlotEvicted _ => None
              end
            end
          end
        end
    end.

(**md
**`T19`: Whenever `mt_get_fast_hit` succeeds (`(node.Flags &&& 0x33C) = 0`, `~refilling`, and `SlotResident v ms`), `mt_get_full_existing` produces the exact same `(state, memotable_state, lru, Ok v)` without running `refresh_or_pull`, `mt_refill_clean`, or allocating; and whenever the slot is active in `g_running`, `g_checking`, or `sl_refilling`, `mt_get_fast_hit` returns `None` so cycles always take the slow path.**
*)
Theorem clean_resident_get_fast_eq fuel caller k s mt lru res :
  (mt_get_fast_hit caller k s mt lru = Some res ->
   mt_get_full_existing fuel caller k s mt lru = Some res) /\
  (forall sl,
     mt_slots mt !! k = Some sl ->
     (sl_node sl ∈ g_running s \/ sl_node sl ∈ g_checking s \/ sl_refilling sl = true) ->
     mt_get_fast_hit caller k s mt lru = None).
Proof.
  split.
  - intros Hfast. unfold mt_get_fast_hit in Hfast.
    destruct (mt_disposed mt) eqn:Edisp; [discriminate|].
    destruct (mt_slots mt !! k) as [sl|] eqn:Esl; [|discriminate].
    destruct (g_nodes s !! sl_node sl) as [d|] eqn:Ed; [|discriminate].
    destruct (sl_payload sl) as [|v ms|ms] eqn:Ep; try discriminate.
    destruct (Z.eqb _ 0%Z && negb (sl_refilling sl)) eqn:Eguard; [|discriminate].
    apply andb_true_iff in Eguard as [Hmask Hnref].
    apply negb_true_iff in Hnref.
    apply clean_ready_idle_mask_iff in Hmask as (Hcl & Hst & Hnrun & Hnchk).
    assert (Hupd : update_if_necessary (S fuel) (sl_node sl) s = Some (s, tt)).
    { cbn [update_if_necessary]. unfold m_bind, get_node, m_return.
      rewrite Ed. destruct (n_kind d); try reflexivity.
      unfold stale_live. rewrite Hcl; simpl. reflexivity. }
    unfold mt_get_full_existing.
    rewrite Edisp, Esl, Hnrun, Hnchk, Hnref, Hupd; simpl.
    unfold mt_pin_slot; rewrite Esl; simpl.
    rewrite lookup_insert_eq; simpl. rewrite Ep.
    unfold mt_unpin_slot; simpl. rewrite lookup_insert_eq; simpl.
    replace (slot_with_pins (sl_pins sl) (slot_with_pins (S (sl_pins sl)) sl)) with sl
      by (destruct sl; reflexivity).
    replace (mt_with_slots (<[k := sl]> (<[k := slot_with_pins (S (sl_pins sl)) sl]> (mt_slots mt)))
               (mt_with_slots (<[k := slot_with_pins (S (sl_pins sl)) sl]> (mt_slots mt)) mt))
      with mt.
    + exact Hfast.
    + unfold mt_with_slots; simpl.
      rewrite insert_insert_eq, insert_id by exact Esl.
      destruct mt; reflexivity.
  - intros sl Esl Hact. unfold mt_get_fast_hit.
    destruct (mt_disposed mt); [reflexivity|].
    rewrite Esl.
    destruct (g_nodes s !! sl_node sl) as [d|]; [|reflexivity].
    destruct (sl_payload sl) as [|v ms|ms]; try reflexivity.
    destruct (Z.eqb _ 0%Z && negb (sl_refilling sl)) eqn:Eg; [|reflexivity].
    exfalso.
    apply andb_true_iff in Eg as [Hmask Hnref].
    apply negb_true_iff in Hnref.
    apply clean_ready_idle_mask_iff in Hmask as (_ & _ & Hnr & Hnc).
    apply bool_decide_eq_false in Hnr.
    apply bool_decide_eq_false in Hnc.
    destruct Hact as [H|[H|H]]; congruence.
Qed.

(** ** 3. Weighted LRU + Oversized-Item Bypass Refinements (`T21`, `T22`) *)

Section WeightedLruPolicy.
  Context {K : Type} `{Countable K}.

  Record wlru_state := {
    wlru_max_weight : nat;
    wlru_entries : list (K * nat);
    wlru_total : nat
  }.

  Definition wlru_inv (wl : wlru_state) : Prop :=
    wlru_total wl = list_sum (snd <$> wlru_entries wl) /\
    NoDup (fst <$> wlru_entries wl).

  (**md
**Unit-weight resident entries exceed the budget exactly when their count does.**
The weighted LRU invariant accounts for each resident payload once.
*)
  Theorem unit_weight_over_budget wl :
    wlru_inv wl -> Forall (fun e => snd e = 1) (wlru_entries wl) ->
    (wlru_max_weight wl < wlru_total wl <-> wlru_max_weight wl < length (wlru_entries wl)).
  Proof.
    intros [Htotal _] Hunit. rewrite Htotal.
    assert (Hsum : list_sum (snd <$> wlru_entries wl) = length (wlru_entries wl)).
    { clear Htotal. unfold list_sum. induction Hunit as [|e es He Hrest IH]; simpl.
      - reflexivity.
      - change (snd e + foldr Nat.add 0 (snd <$> es) = S (length es)). rewrite He, IH. reflexivity. }
    now rewrite Hsum.
  Qed.

  Definition wlru_empty (max_w : nat) : wlru_state :=
    {| wlru_max_weight := max_w; wlru_entries := []; wlru_total := 0 |}.

  Lemma wlru_inv_empty max_w : wlru_inv (wlru_empty max_w).
  Proof. split; [reflexivity | apply NoDup_nil_2]. Qed.

  Fixpoint list_remove_key (k : K) (xs : list (K * nat)) : list (K * nat) * nat :=
    match xs with
    | [] => ([], 0)
    | (k0, w0) :: rest =>
      if decide (k = k0) then (rest, w0)
      else
        let '(rest', wr) := list_remove_key k rest in
        ((k0, w0) :: rest', wr)
    end.

  Lemma list_remove_key_spec k xs :
    NoDup (fst <$> xs) ->
    let '(xs', wr) := list_remove_key k xs in
    NoDup (fst <$> xs') /\
    k ∉ fst <$> xs' /\
    (forall x, x ∈ fst <$> xs' -> x ∈ fst <$> xs /\ x <> k) /\
    list_sum (snd <$> xs) = wr + list_sum (snd <$> xs') /\
    ((k ∉ fst <$> xs /\ xs' = xs /\ wr = 0) \/
     (exists w, (k, w) ∈ xs /\ wr = w)).
  Proof.
    induction xs as [|[k0 w0] rest IH]; intros Hnd; simpl.
    - split_and!; [apply NoDup_nil_2 | set_solver | set_solver | reflexivity | left; split_and!; [set_solver | reflexivity | reflexivity]].
    - apply NoDup_cons in Hnd as [Hnin0 Hnd_r].
      destruct (decide (k = k0)) as [<-|Hne].
      + split_and!; [exact Hnd_r | exact Hnin0 | | reflexivity | right; exists w0; split; [left | reflexivity]].
        intros x Hx. split; [by right | intros ->; contradiction].
      + specialize (IH Hnd_r).
        destruct (list_remove_key k rest) as [rest' wr].
        destruct IH as (Hnd' & Hnin' & Hsub' & Hsum' & Hcases).
        simpl. split_and!.
        * apply NoDup_cons_2; [intros Hin; destruct (Hsub' k0 Hin) as [Hc _]; contradiction | exact Hnd'].
        * intros [Heq|Hin]%elem_of_cons; [contradiction | contradiction].
        * intros x [->|Hx]%elem_of_cons.
          -- split; [left | symmetry; exact Hne].
          -- destruct (Hsub' x Hx) as [Hx_in Hx_ne]. split; [by right | exact Hx_ne].
        * unfold fmap in *; simpl in *; lia.
        * destruct Hcases as [(Hnk & -> & ->) | (w & Hkw & ->)].
          -- left. split_and!; [intros [Heq|Hin]%elem_of_cons; contradiction | reflexivity | reflexivity].
          -- right. exists w. split; [by right | reflexivity].
  Qed.

  Definition wlru_remove (k : K) (wl : wlru_state) : wlru_state :=
    let '(es', wr) := list_remove_key k (wlru_entries wl) in
    {| wlru_max_weight := wlru_max_weight wl;
       wlru_entries := es';
       wlru_total := wlru_total wl - wr |}.

  Lemma wlru_remove_inv k wl :
    wlru_inv wl ->
    wlru_inv (wlru_remove k wl) /\
    k ∉ fst <$> wlru_entries (wlru_remove k wl).
  Proof.
    intros [Htot Hnd]. unfold wlru_remove.
    pose proof (list_remove_key_spec k (wlru_entries wl) Hnd) as Hspec.
    destruct (list_remove_key k (wlru_entries wl)) as [es' wr].
    destruct Hspec as (Hnd' & Hnin' & _ & Hsum' & _).
    split; [split; [unfold fmap in *; simpl in *; lia | exact Hnd'] | exact Hnin'].
  Qed.

  Definition wlru_touch (k : K) (wl : wlru_state) : wlru_state :=
    let '(es', wr) := list_remove_key k (wlru_entries wl) in
    if decide (k ∈ fst <$> wlru_entries wl) then
      {| wlru_max_weight := wlru_max_weight wl;
         wlru_entries := (k, wr) :: es';
         wlru_total := wlru_total wl |}
    else wl.

  Lemma wlru_touch_inv k wl :
    wlru_inv wl ->
    wlru_inv (wlru_touch k wl) /\ wlru_total (wlru_touch k wl) = wlru_total wl.
  Proof.
    intros [Htot Hnd]. unfold wlru_touch.
    pose proof (list_remove_key_spec k (wlru_entries wl) Hnd) as Hspec.
    destruct (list_remove_key k (wlru_entries wl)) as [es' wr].
    destruct Hspec as (Hnd' & Hnin' & _ & Hsum' & _).
    destruct (decide (k ∈ fst <$> wlru_entries wl)).
    - split; [split; simpl; [unfold fmap in *; simpl in *; lia | apply NoDup_cons_2; assumption] | reflexivity].
    - split; [split; assumption | reflexivity].
  Qed.

  (** Find the LRU-most (rightmost) unpinned entry to evict. *)
  Fixpoint find_lru_unpinned (pinned : K -> bool) (xs : list (K * nat)) : option K :=
    match xs with
    | [] => None
    | (k, _) :: rest =>
      match find_lru_unpinned pinned rest with
      | Some kv => Some kv
      | None => if pinned k then None else Some k
      end
    end.

  Lemma find_lru_unpinned_spec pinned xs :
    match find_lru_unpinned pinned xs with
    | Some kv => kv ∈ fst <$> xs /\ pinned kv = false
    | None => forall k, k ∈ fst <$> xs -> pinned k = true
    end.
  Proof.
    induction xs as [|[k w] rest IH]; simpl.
    - intros k Hbad; inversion Hbad.
    - destruct (find_lru_unpinned pinned rest) as [kv|].
      + destruct IH as [Hin Hp]. split; [by right | exact Hp].
      + destruct (pinned k) eqn:Epk.
        * intros x [->|Hx]%elem_of_cons; [exact Epk | exact (IH x Hx)].
        * split; [left | exact Epk].
  Qed.

  Fixpoint wlru_trim_fuel (pinned : K -> bool) (fuel : nat) (wl : wlru_state)
      : wlru_state * list K :=
    match fuel with
    | 0 => (wl, [])
    | S f =>
      if decide (wlru_max_weight wl < wlru_total wl) then
        match find_lru_unpinned pinned (wlru_entries wl) with
        | None => (wl, [])
        | Some kv =>
          let wl1 := wlru_remove kv wl in
          let '(wl2, evs) := wlru_trim_fuel pinned f wl1 in
          (wl2, kv :: evs)
        end
      else (wl, [])
    end.

  Definition wlru_trim (pinned : K -> bool) (wl : wlru_state) : wlru_state * list K :=
    wlru_trim_fuel pinned (length (wlru_entries wl)) wl.

  Lemma list_remove_key_length_in k xs :
    NoDup (fst <$> xs) ->
    k ∈ fst <$> xs ->
    S (length (list_remove_key k xs).1) = length xs.
  Proof.
    induction xs as [|[k0 w0] rest IH]; intros Hnd Hin; simpl in *.
    - inversion Hin.
    - apply NoDup_cons in Hnd as [Hnin0 Hnd_r].
      destruct (decide (k = k0)) as [<-|Hne]; [reflexivity|].
      apply elem_of_cons in Hin as [Heq|Hin]; [contradiction|].
      specialize (IH Hnd_r Hin).
      destruct (list_remove_key k rest) as [r' wr]; simpl in *. lia.
  Qed.

  Lemma wlru_trim_fuel_spec pinned fuel wl :
    wlru_inv wl ->
    length (wlru_entries wl) <= fuel ->
    let '(wl', evs) := wlru_trim_fuel pinned fuel wl in
    wlru_inv wl' /\
    wlru_max_weight wl' = wlru_max_weight wl /\
    (forall kv, kv ∈ evs -> pinned kv = false) /\
    ((forall k, pinned k = false) -> wlru_total wl' <= wlru_max_weight wl').
  Proof.
    revert wl.
    induction fuel as [|f IH]; intros wl Hinv Hlen; simpl.
    - assert (Hemp : wlru_entries wl = []) by (destruct (wlru_entries wl); [reflexivity | simpl in Hlen; lia]).
      pose proof (proj1 Hinv) as Htot. rewrite Hemp in Htot. unfold list_sum in Htot; simpl in Htot.
      split_and!; [exact Hinv | reflexivity | intros kv Hbad; inversion Hbad | intros _; lia].
    - destruct (decide (wlru_max_weight wl < wlru_total wl)) as [Hover|Hok].
      + pose proof (find_lru_unpinned_spec pinned (wlru_entries wl)) as Hfind.
        destruct (find_lru_unpinned pinned (wlru_entries wl)) as [kv|].
        * destruct Hfind as [Hin_kv Hnp_kv].
          destruct (wlru_remove_inv kv wl Hinv) as [Hinv1 _].
          assert (Hlen1 : length (wlru_entries (wlru_remove kv wl)) <= f).
          { unfold wlru_remove; simpl.
            pose proof (list_remove_key_length_in kv (wlru_entries wl) (proj2 Hinv) Hin_kv) as Hrm_len.
            destruct (list_remove_key kv (wlru_entries wl)); simpl in *; lia. }
          specialize (IH (wlru_remove kv wl) Hinv1 Hlen1).
          destruct (wlru_trim_fuel pinned f (wlru_remove kv wl)) as [wl2 evs].
          destruct IH as (Hinv2 & Hmw2 & Hevs2 & Hcap2).
          split_and!; [exact Hinv2 | rewrite Hmw2; unfold wlru_remove; destruct (list_remove_key kv (wlru_entries wl)); reflexivity | | exact Hcap2].
          intros x [->|Hx]%elem_of_cons; [exact Hnp_kv | exact (Hevs2 x Hx)].
        * split_and!; [exact Hinv | reflexivity | intros kv Hbad; inversion Hbad |].
          intros Hall_unp.
          destruct (wlru_entries wl) as [|[k0 w0] r0] eqn:Ees.
          -- destruct Hinv as [Htot _]. rewrite Ees in Htot. unfold list_sum in Htot; simpl in Htot; lia.
          -- exfalso. assert (Hp0 : pinned k0 = true) by (apply Hfind; simpl; left).
             rewrite (Hall_unp k0) in Hp0. discriminate.
      + split_and!; [exact Hinv | reflexivity | intros kv Hbad; inversion Hbad | intros _; lia].
  Qed.

  (** Ruling R5 admission: oversized single items (`w > max_weight`) bypass the LRU ring directly! *)
  Definition wlru_admit_r5 (pinned : K -> bool) (k : K) (w : nat) (wl : wlru_state)
      : wlru_state * list K :=
    let wl0 := wlru_remove k wl in
    if decide (wlru_max_weight wl0 < w) then
      let '(wl1, evs) := wlru_trim pinned wl0 in
      (wl1, k :: evs)
    else
      let wl_ins := {| wlru_max_weight := wlru_max_weight wl0;
                       wlru_entries := (k, w) :: wlru_entries wl0;
                       wlru_total := w + wlru_total wl0 |} in
      wlru_trim pinned wl_ins.

  (**md
  **`T21`: Weighted LRU maintains `wlru_inv` (`wlru_total = Σ weights` and `NoDup`), enforces `wlru_total <= wlru_max_weight` whenever slots are unpinned, and emits eviction lists `evs` whose corresponding `[ActEvictPayload kv | kv <- evs]` steps preserve `dag_inv` and project to `[]` under `strip_evictions` (refining `Pure/MemoTable.v`'s demonic eviction oracle).**
  *)
  Theorem weighted_lru_refines_demonic_eviction
      {SigId EffId SVal V Stamp Out : Type}
      `{Countable SigId, Countable EffId, EqDecision SVal, EqDecision Stamp, EqDecision Out}
      (obs_eq : V -> V -> Prop) `{!Equivalence obs_eq}
      (rule_eval : gmap SigId SVal -> K -> r_outcome V * list SigId)
      (Hframe : forall s1 s2 k0,
         (forall sg, sg ∈ (rule_eval s1 k0).2 -> s1 !! sg = s2 !! sg) ->
         outcome_obs_eq obs_eq (rule_eval s1 k0).1 (rule_eval s2 k0).1 /\
         (rule_eval s1 k0).2 = (rule_eval s2 k0).2)
      (all_effects : list EffId)
      (eff_eval : EffId -> gmap SigId SVal -> (K -> r_outcome V) -> Out * list K * list SigId)
      (Hcong : forall eid s1 s2 rd1 rd2,
         let '(out1, ks1, ss1) := eff_eval eid s1 rd1 in
         (forall sg, sg ∈ ss1 -> s1 !! sg = s2 !! sg) ->
         (forall k0, k0 ∈ ks1 -> outcome_obs_eq obs_eq (rd1 k0) (rd2 k0)) ->
         eff_eval eid s1 rd1 = eff_eval eid s2 rd2)
      pinned k w wl (cm : poly_cutoff V Stamp) (st : dag_state SigId K EffId SVal V Stamp Out) :
    wlru_inv wl ->
    cutoff_sound obs_eq cm ->
    dag_inv obs_eq rule_eval eff_eval cm st ->
    let '(wl', evs) := wlru_admit_r5 pinned k w wl in
    let ev_acts : list (dag_action SigId K SVal) := ActEvictPayload <$> evs in
    wlru_inv wl' /\
    ((forall x, pinned x = false) -> wlru_total wl' <= wlru_max_weight wl') /\
    strip_evictions ev_acts = [] /\
    (exists st' outs,
       dag_run_fueled rule_eval all_effects eff_eval (length ev_acts) cm true ev_acts st = Some (st', outs) /\
       outs = [] /\
       dg_sigs st' = dg_sigs st /\
       dag_inv obs_eq rule_eval eff_eval cm st').
  Proof.
    intros Hinv Hcs Hdinv.
    unfold wlru_admit_r5.
    destruct (wlru_remove_inv k wl Hinv) as [Hinv0 Hnin0].
    set (wl0 := wlru_remove k wl) in *.
    assert (Hacts_run : forall evs0,
      let acts0 : list (dag_action SigId K SVal) := ActEvictPayload <$> evs0 in
      strip_evictions acts0 = [] /\
      (exists st' outs,
         dag_run_fueled rule_eval all_effects eff_eval (length acts0) cm true acts0 st = Some (st', outs) /\
         outs = [] /\
         dg_sigs st' = dg_sigs st /\
         dag_inv obs_eq rule_eval eff_eval cm st')).
    { intros evs0. split.
      - induction evs0 as [|kv rest IH]; simpl; [reflexivity | exact IH].
      - revert st Hdinv.
        induction evs0 as [|kv rest IH]; intros st0 Hdinv0; cbv zeta; cbn [fmap list_fmap length dag_run_fueled].
        + exists st0, []. split_and!; try reflexivity; exact Hdinv0.
        + pose proof (dag_step_inv obs_eq rule_eval Hframe all_effects eff_eval Hcong cm true (ActEvictPayload kv) st0 Hcs Hdinv0) as Hstep.
          assert (Hsigs_ev : dg_sigs (dag_step rule_eval all_effects eff_eval cm true (ActEvictPayload kv) st0).1 = dg_sigs st0 /\
                             (dag_step rule_eval all_effects eff_eval cm true (ActEvictPayload kv) st0).2 = None).
          { simpl. destruct (dg_slots st0 !! kv); [case_bool_decide|]; split; reflexivity. }
          destruct (dag_step rule_eval all_effects eff_eval cm true (ActEvictPayload kv) st0) as [st1 mr1].
          simpl in Hsigs_ev.
          destruct Hstep as [Hdinv1 _], Hsigs_ev as [Hs1 ->].
          destruct (IH st1 Hdinv1) as (st2 & outs2 & Hrun2 & -> & Hs2 & Hdinv2).
          cbn [fmap list_fmap] in Hrun2 |- *. rewrite Hrun2. exists st2, []. split_and!; [reflexivity | reflexivity | congruence | exact Hdinv2]. }
    destruct (decide (wlru_max_weight wl0 < w)) as [Hov|Hfit].
    - pose proof (wlru_trim_fuel_spec pinned (length (wlru_entries wl0)) wl0 Hinv0 (le_n _)) as Htr0.
      unfold wlru_trim.
      destruct (wlru_trim_fuel pinned (length (wlru_entries wl0)) wl0) as [wl1 evs].
      destruct Htr0 as (Hinv1 & _ & _ & Hcap1).
      destruct (Hacts_run (k :: evs)) as [Hstr Hrun].
      split_and!; [exact Hinv1 | exact Hcap1 | exact Hstr | exact Hrun].
    - set (wl_ins := {| wlru_max_weight := wlru_max_weight wl0;
                        wlru_entries := (k, w) :: wlru_entries wl0;
                        wlru_total := w + wlru_total wl0 |}).
      assert (Hinv_ins : wlru_inv wl_ins).
      { destruct Hinv0 as [Htot0 Hnd0]. split; simpl; [unfold fmap in *; simpl in *; lia | apply NoDup_cons_2; assumption]. }
      pose proof (wlru_trim_fuel_spec pinned (length (wlru_entries wl_ins)) wl_ins Hinv_ins (le_n _)) as Htr.
      unfold wlru_trim.
      destruct (wlru_trim_fuel pinned (length (wlru_entries wl_ins)) wl_ins) as [wl' evs].
      destruct Htr as (Hinv' & _ & _ & Hcap').
      destruct (Hacts_run evs) as [Hstr Hrun].
      split_and!; [exact Hinv' | exact Hcap' | exact Hstr | exact Hrun].
  Qed.

  (** Naive admission without Ruling R5: inserts `(k, w)` at MRU head and trims from LRU tail. *)
  Definition wlru_admit_naive_no_bypass (pinned : K -> bool) (k : K) (w : nat) (wl : wlru_state)
      : wlru_state * list K :=
    let wl0 := wlru_remove k wl in
    let wl_ins := {| wlru_max_weight := wlru_max_weight wl0;
                     wlru_entries := (k, w) :: wlru_entries wl0;
                     wlru_total := w + wlru_total wl0 |} in
    wlru_trim pinned wl_ins.

  (**md
  **`T22` (Ruling R5): When a freshly computed value is oversized (`wlru_max_weight wl < w`, including `wlru_max_weight wl = 0` and `0 < w`) on a within-budget cache (`wlru_total wl <= wlru_max_weight wl` and `k ∉ fst <$> wlru_entries wl`), `wlru_admit_r5` leaves the entire warm LRU (`wlru_entries wl` and `wlru_total wl`) 100% intact and emits `[k]` (`[ActEvictPayload k]`); whereas `wlru_admit_naive_no_bypass` flushes every unpinned warm entry to `[]`!**
  *)
  Theorem oversized_item_bypass_preserves_cache pinned k w wl :
    wlru_inv wl ->
    wlru_total wl <= wlru_max_weight wl ->
    k ∉ fst <$> wlru_entries wl ->
    wlru_max_weight wl < w ->
    wlru_admit_r5 pinned k w wl = (wl, [k]) /\
    ((forall x, pinned x = false) ->
       (wlru_admit_naive_no_bypass pinned k w wl).1 =
         {| wlru_max_weight := wlru_max_weight wl; wlru_entries := []; wlru_total := 0 |}).
  Proof.
    intros [Htot Hnd] Hle Hnin Hover.
    pose proof (list_remove_key_spec k (wlru_entries wl) Hnd) as Hrm.
    destruct (list_remove_key k (wlru_entries wl)) as [es0 wr0] eqn:Erm.
    destruct Hrm as (_ & _ & _ & _ & [(_ & -> & ->) | (w_bad & Hin_bad & _)]);
      [|exfalso; apply Hnin, list_elem_of_fmap; exists (k, w_bad); auto].
    assert (Hwl0 : wlru_remove k wl = wl).
    { unfold wlru_remove. rewrite Erm. destruct wl; simpl in *; f_equal; lia. }
    split.
    - unfold wlru_admit_r5. rewrite Hwl0.
      rewrite decide_True by exact Hover.
      unfold wlru_trim.
      destruct (wlru_entries wl) as [|[k0 w0] rest] eqn:Ees; simpl; [destruct wl; simpl in *; subst; reflexivity|].
      rewrite decide_False by lia. reflexivity.
    - intros Hall_unp.
      unfold wlru_admit_naive_no_bypass, wlru_trim. rewrite Hwl0; simpl.
      assert (Hdrain : forall n xs tot0,
        length xs = n ->
        NoDup (fst <$> xs) ->
        k ∉ fst <$> xs ->
        tot0 = list_sum (snd <$> xs) ->
        (wlru_trim_fuel pinned (S n)
           {| wlru_max_weight := wlru_max_weight wl;
              wlru_entries := (k, w) :: xs;
              wlru_total := w + tot0 |}).1 =
        {| wlru_max_weight := wlru_max_weight wl; wlru_entries := []; wlru_total := 0 |}).
      { induction n as [|n' IH]; intros xs tot0 Hlen Hnd_x Hnin_x Htot_x.
        - destruct xs; [|discriminate]. unfold list_sum in Htot_x; simpl in Htot_x. subst tot0.
          simpl. rewrite decide_True by lia. rewrite (Hall_unp k).
          unfold wlru_remove; simpl. rewrite decide_True by reflexivity.
          simpl. f_equal. lia.
        - destruct xs as [|[kx wx] rx]; [discriminate|].
          remember (S n') as sn; simpl; subst sn. rewrite decide_True by lia.
          set (tail_es := (kx, wx) :: rx) in *.
          pose proof (find_lru_unpinned_spec pinned tail_es) as Hft.
          change (match find_lru_unpinned pinned rx with
                  | Some kv => Some kv
                  | None => if pinned kx then None else Some kx
                  end) with (find_lru_unpinned pinned tail_es).
          destruct (find_lru_unpinned pinned tail_es) as [kv|].
          + destruct Hft as [Hin_kv _].
            assert (Hkv_ne_k : kv <> k) by (intros ->; contradiction).
            pose proof (list_remove_key_spec kv tail_es Hnd_x) as Hrm_t.
            pose proof (list_remove_key_length_in kv tail_es Hnd_x Hin_kv) as Hrm_l.
            assert (Hrm_step :
              wlru_remove kv {| wlru_max_weight := wlru_max_weight wl;
                                wlru_entries := (k, w) :: tail_es;
                                wlru_total := w + tot0 |} =
              {| wlru_max_weight := wlru_max_weight wl;
                 wlru_entries := (k, w) :: (list_remove_key kv tail_es).1;
                 wlru_total := w + tot0 - (list_remove_key kv tail_es).2 |}).
            { unfold wlru_remove. cbn [wlru_max_weight wlru_entries wlru_total list_remove_key].
              destruct (decide (kv = k)); [contradiction|].
              destruct (list_remove_key kv tail_es) as [t' w']; reflexivity. }
            cbv beta iota zeta. rewrite Hrm_step.
            destruct (list_remove_key kv tail_es) as [tail_es' wr_t].
            destruct Hrm_t as (Hnd_t' & _ & Hsub_t' & Hsum_t' & _).
            simpl in Hrm_l.
            replace ((k, w) :: (tail_es', wr_t).1) with ((k, w) :: tail_es') by reflexivity.
            replace (w + tot0 - (tail_es', wr_t).2) with (w + list_sum (snd <$> tail_es'))
              by (subst tail_es; unfold fmap in *; simpl in *; lia).
            assert (Hlen_t' : length tail_es' = n') by (subst tail_es; simpl in Hrm_l, Hlen; lia).
            assert (Hnin_t' : k ∉ fst <$> tail_es')
              by (intros Hbad; destruct (Hsub_t' k Hbad) as [Hc _]; contradiction).
            transitivity ((wlru_trim_fuel pinned (S n')
              {| wlru_max_weight := wlru_max_weight wl;
                 wlru_entries := (k, w) :: tail_es';
                 wlru_total := w + list_sum (snd <$> tail_es') |}).1).
            { destruct (wlru_trim_fuel pinned (S n') _); reflexivity. }
            exact (IH tail_es' (list_sum (snd <$> tail_es')) Hlen_t' Hnd_t' Hnin_t' eq_refl).
          + exfalso. assert (Hp : pinned kx = true) by (apply Hft; subst tail_es; simpl; left).
            rewrite (Hall_unp kx) in Hp. discriminate. }
      exact (Hdrain (length (wlru_entries wl)) (wlru_entries wl) (wlru_total wl) eq_refl Hnd Hnin Htot).
  Qed.

End WeightedLruPolicy.

(** ** 4. Zero-allocation `SourceList` in-place cursor hit on `Clean` refill (`T23`) *)

Fixpoint replay_tracked_reads (self : node_id) (srcs : list node_id) (w : EdgeWorld)
    : option EdgeWorld :=
  match srcs with
  | [] => Some w
  | s :: rest =>
    match sources_add self s w with
    | None => None
    | Some w1 => replay_tracked_reads self rest w1
    end
  end.

Lemma replay_tracked_reads_from_set self slots :
  forall rem k w_base,
    length slots - k = rem ->
    k <= length slots ->
    replay_tracked_reads self (fst <$> drop k slots)
      (set_sources self {| source_slots := slots; source_cursor := k |} w_base) =
    Some (set_sources self {| source_slots := slots; source_cursor := length slots |} w_base).
Proof.
  induction rem as [|rem' IH]; intros k w_base Hrem Hle.
  - assert (Hk : k = length slots) by lia. subst k.
    rewrite drop_ge by lia. reflexivity.
  - assert (Hlt : k < length slots) by lia.
    destruct (lookup_lt_is_Some_2 slots k Hlt) as [[src mh] Eslot].
    rewrite (drop_S slots (src, mh) k Eslot). simpl.
    unfold sources_add.
    assert (Hso : sources_of (set_sources self {| source_slots := slots; source_cursor := k |} w_base) self =
                  {| source_slots := slots; source_cursor := k |}).
    { unfold sources_of, set_sources; simpl. rewrite lookup_insert_eq. reflexivity. }
    rewrite Hso; simpl.
    rewrite Eslot; simpl.
    rewrite decide_True by reflexivity.
    assert (Hset2 :
      set_sources self {| source_slots := slots; source_cursor := S k |}
        (set_sources self {| source_slots := slots; source_cursor := k |} w_base) =
      set_sources self {| source_slots := slots; source_cursor := S k |} w_base).
    { unfold set_sources; simpl. rewrite insert_insert_eq. reflexivity. }
    rewrite Hset2.
    apply (IH (S k) w_base); lia.
Qed.

(**md
**`T23`: When a `Clean` slot `self` holds settled upstream slots `world_sources w !! self = Some {| source_slots := slots; source_cursor := length slots |}`, replaying its deterministic read sequence `fst <$> slots` from `sources_begin_run self w` hits the in-place cursor branch at every step, mutates **zero** `ObserverSet`s (`world_observers w_mid = world_observers w`), and `sources_end_run self w_mid` restores the exact `EdgeWorld` `w` (`Some w`).**
*)
Theorem refill_cursor_inplace_hit self slots w :
  world_sources w !! self = Some {| source_slots := slots; source_cursor := length slots |} ->
  exists w_mid,
    replay_tracked_reads self (fst <$> slots) (sources_begin_run self w) = Some w_mid /\
    world_observers w_mid = world_observers w /\
    sources_of w_mid self = {| source_slots := slots; source_cursor := length slots |} /\
    sources_end_run self w_mid = Some w.
Proof.
  intros Hws.
  assert (Hso_w : sources_of w self = {| source_slots := slots; source_cursor := length slots |}).
  { unfold sources_of. rewrite Hws. reflexivity. }
  unfold sources_begin_run. rewrite Hso_w; simpl.
  pose proof (replay_tracked_reads_from_set self slots (length slots) 0 w ltac:(lia) ltac:(lia)) as Hrep.
  rewrite drop_0 in Hrep.
  set (w_mid := set_sources self {| source_slots := slots; source_cursor := length slots |} w).
  exists w_mid.
  assert (Hw_eq : w_mid = w).
  { unfold w_mid, set_sources. destruct w as [obs srcs]; simpl in *.
    rewrite insert_id by exact Hws. reflexivity. }
  split_and!.
  - exact Hrep.
  - rewrite Hw_eq. reflexivity.
  - rewrite Hw_eq. exact Hso_w.
  - rewrite Hw_eq. unfold sources_end_run. rewrite Hso_w; simpl.
    rewrite decide_False by lia. reflexivity.
Qed.

(** ** 5. `memoTable` CE sugar and pointwise `MemoTable.at` / `MemoTable.tryAt` descriptors (`T29`–`T30`, `W8`) *)

Inductive mt_ce_reading (V : Type) : Type :=
  | MTReady (v : V)
  | MTPending (src : nat)
  | MTFailed (ex : nat) (origin : nat).

Arguments MTReady {V} _.
Arguments MTPending {V} _.
Arguments MTFailed {V} _ _.

Inductive mt_user_reading (V : Type) : Type :=
  | UReady (v : V)
  | UPending
  | UFailed (ex : nat).

Arguments UReady {V} _.
Arguments UPending {V}.
Arguments UFailed {V} _.

Definition mt_to_user_reading {V : Type} (r : mt_ce_reading V) : mt_user_reading V :=
  match r with
  | MTReady v => UReady v
  | MTPending _ => UPending
  | MTFailed ex _ => UFailed ex
  end.

Record mt_at_desc (K V : Type) := {
  mad_graph : nat;
  mad_key : K;
  mad_read : K -> mt_ce_reading V
}.

Arguments Build_mt_at_desc {K V} _ _ _.
Arguments mad_graph {K V} _.
Arguments mad_key {K V} _.
Arguments mad_read {K V} _.

Record mt_try_at_desc (K V : Type) := {
  mtad_graph : nat;
  mtad_key : K;
  mtad_read : K -> mt_ce_reading V
}.

Arguments Build_mt_try_at_desc {K V} _ _ _.
Arguments mtad_graph {K V} _.
Arguments mtad_key {K V} _.
Arguments mtad_read {K V} _.

Definition mt_at {K V : Type} (k : K) (g : nat) (rd : K -> mt_ce_reading V) : mt_at_desc K V :=
  {| mad_graph := g; mad_key := k; mad_read := rd |}.

Definition mt_try_at {K V : Type} (k : K) (g : nat) (rd : K -> mt_ce_reading V) : mt_try_at_desc K V :=
  {| mtad_graph := g; mtad_key := k; mtad_read := rd |}.

Definition mt_at_read_tracked {K V : Type} (d : mt_at_desc K V) : mt_ce_reading V :=
  mad_read d (mad_key d).

Definition mt_at_try_read_tracked {K V : Type} (d : mt_at_desc K V) : mt_ce_reading (mt_user_reading V) :=
  MTReady (mt_to_user_reading (mad_read d (mad_key d))).

Definition mt_try_at_read_tracked {K V : Type} (d : mt_try_at_desc K V) : mt_ce_reading (mt_user_reading V) :=
  MTReady (mt_to_user_reading (mtad_read d (mtad_key d))).

Definition mt_ce_bind {A B : Type} (ra : mt_ce_reading A) (f : A -> mt_ce_reading B) : mt_ce_reading B :=
  match ra with
  | MTReady a => f a
  | MTPending src => MTPending src
  | MTFailed ex orig => MTFailed ex orig
  end.

Definition mt_merge_at {K A B : Type} (d1 : mt_at_desc K A) (d2 : mt_at_desc K B) : mt_ce_reading (A * B) :=
  mt_ce_bind (mt_at_read_tracked d1) (fun a =>
  mt_ce_bind (mt_at_read_tracked d2) (fun b => MTReady (a, b))).

Definition mt_dyn_bind_at {K V U : Type}
    (rk : mt_ce_reading K) (g : nat) (rd : K -> mt_ce_reading V) (cont : V -> mt_ce_reading U)
    : mt_ce_reading U :=
  mt_ce_bind rk (fun k => mt_ce_bind (mt_at_read_tracked (mt_at k g rd)) cont).

(**md
**`T29`: Pointwise `MemoTable.at`, `MemoTable.tryAt`, and `tryRead` descriptors preserve graph identity, tracked `Get`/`TryGet` readings, left-to-right `and!` unready precedence, and dynamic outer-key switching across all reactive CEs.**
*)
Theorem memotable_at_descriptor_refines_get_and_try_get
    (K V W U : Type) (g : nat) (k1 : K) (k2 : K)
    (rd1 : K -> mt_ce_reading V) (rd2 : K -> mt_ce_reading W)
    (rk : mt_ce_reading K) (cont : V -> mt_ce_reading U) :
  mad_graph (mt_at k1 g rd1) = g /\
  mtad_graph (mt_try_at k1 g rd1) = g /\
  mt_at_read_tracked (mt_at k1 g rd1) = rd1 k1 /\
  mt_at_try_read_tracked (mt_at k1 g rd1) = mt_try_at_read_tracked (mt_try_at k1 g rd1) /\
  mt_try_at_read_tracked (mt_try_at k1 g rd1) = MTReady (mt_to_user_reading (rd1 k1)) /\
  mt_merge_at (mt_at k1 g rd1) (mt_at k2 g rd2) =
    match rd1 k1 with
    | MTPending src => MTPending src
    | MTFailed ex orig => MTFailed ex orig
    | MTReady a =>
      match rd2 k2 with
      | MTPending src => MTPending src
      | MTFailed ex orig => MTFailed ex orig
      | MTReady b => MTReady (a, b)
      end
    end /\
  mt_dyn_bind_at rk g rd1 cont =
    match rk with
    | MTPending src => MTPending src
    | MTFailed ex orig => MTFailed ex orig
    | MTReady k => mt_ce_bind (rd1 k) cont
    end.
Proof.
  unfold mt_at, mt_try_at, mt_at_read_tracked, mt_at_try_read_tracked,
         mt_try_at_read_tracked, mt_merge_at, mt_dyn_bind_at; simpl.
  split_and!; [reflexivity | reflexivity | reflexivity | reflexivity | reflexivity | |].
  - destruct (rd1 k1); simpl; [destruct (rd2 k2); reflexivity | reflexivity | reflexivity].
  - destruct rk; simpl; reflexivity.
Qed.

Record table_ce_state (K : Type) := {
  tce_depth : nat;
  tce_tracking : bool;
  tce_has_key : bool;
  tce_key : K
}.

Arguments Build_table_ce_state {K} _ _ _ _.
Arguments tce_depth {K} _.
Arguments tce_tracking {K} _.
Arguments tce_has_key {K} _.
Arguments tce_key {K} _.

Inductive table_ce_res (A : Type) : Type :=
  | TCVal (a : A)
  | TCPending (src : nat)
  | TCThrow (ex : nat).

Arguments TCVal {A} _.
Arguments TCPending {A} _.
Arguments TCThrow {A} _.

Definition with_table_slot {K V : Type}
    (k : K) (body : table_ce_state K -> table_ce_state K * table_ce_res V)
    (st : table_ce_state K) : table_ce_state K * table_ce_res V :=
  let st_in := {| tce_depth := S (tce_depth st);
                  tce_tracking := true;
                  tce_has_key := true;
                  tce_key := k |} in
  let '(st_after, res) := body st_in in
  ({| tce_depth := tce_depth st;
      tce_tracking := tce_tracking st;
      tce_has_key := tce_has_key st;
      tce_key := tce_key st |}, res).

Definition read_table_key {K : Type} (missing_ex : nat) (st : table_ce_state K)
    : table_ce_state K * table_ce_res K :=
  if tce_has_key st then (st, TCVal (tce_key st))
  else (st, TCThrow missing_ex).

Definition table_bind_return_eval {K A V : Type}
    (wrap_ex : nat -> nat)
    (read_src : table_ce_state K -> table_ce_state K * table_ce_res A)
    (f : A -> table_ce_state K -> table_ce_state K * table_ce_res V)
    (st : table_ce_state K) : table_ce_state K * table_ce_res V :=
  let prev_trk := tce_tracking st in
  let st_trk := {| tce_depth := tce_depth st;
                   tce_tracking := true;
                   tce_has_key := tce_has_key st;
                   tce_key := tce_key st |} in
  let '(st1, ra) := read_src st_trk in
  match ra with
  | TCPending src =>
    ({| tce_depth := tce_depth st1; tce_tracking := prev_trk;
        tce_has_key := tce_has_key st1; tce_key := tce_key st1 |}, TCPending src)
  | TCThrow ex =>
    ({| tce_depth := tce_depth st1; tce_tracking := prev_trk;
        tce_has_key := tce_has_key st1; tce_key := tce_key st1 |}, TCThrow ex)
  | TCVal a =>
    let st_closed := {| tce_depth := tce_depth st1;
                        tce_tracking := false;
                        tce_has_key := tce_has_key st1;
                        tce_key := tce_key st1 |} in
    let '(st2, rv) := f a st_closed in
    let rv' := match rv with TCPending src => TCThrow (wrap_ex src) | other => other end in
    ({| tce_depth := tce_depth st2; tce_tracking := prev_trk;
        tce_has_key := tce_has_key st2; tce_key := tce_key st2 |}, rv')
  end.

(**md
**`T30`: `memoTable` CE evaluation preserves outer `memoTable.key` and depth across arbitrary reentrant `Get` calls (including throwing or pending inner slots), runs reactive binds with `tce_tracking = true` and terminal `return` computations with `tce_tracking = false` (wrapping closed-tail `NotReadyException`), and rejects out-of-scope `memoTable.key` reads.**
*)
Theorem memotable_ce_reentrant_key_and_closed_tail_eq
    (K A V : Type) (missing_ex : nat) (wrap_ex : nat -> nat)
    (k_outer k_inner : K) (st0 : table_ce_state K)
    (inner_body : table_ce_state K -> table_ce_state K * table_ce_res V)
    (read_src : table_ce_state K -> table_ce_state K * table_ce_res A)
    (f : A -> table_ce_state K -> table_ce_state K * table_ce_res V) :
  (tce_has_key st0 = false ->
     (read_table_key missing_ex st0).2 = TCThrow missing_ex) /\
  (let outer_body (st_o : table_ce_state K) :=
     let '(st_mid, _) := with_table_slot k_inner inner_body st_o in
     read_table_key missing_ex st_mid in
   let '(st_end, r_key) := with_table_slot k_outer outer_body st0 in
   r_key = TCVal k_outer /\
   st_end = st0) /\
  (forall st1 a st2 rv,
     read_src {| tce_depth := tce_depth st0; tce_tracking := true;
                 tce_has_key := tce_has_key st0; tce_key := tce_key st0 |} = (st1, TCVal a) ->
     f a {| tce_depth := tce_depth st1; tce_tracking := false;
            tce_has_key := tce_has_key st1; tce_key := tce_key st1 |} = (st2, rv) ->
     table_bind_return_eval wrap_ex read_src f st0 =
       ({| tce_depth := tce_depth st2; tce_tracking := tce_tracking st0;
           tce_has_key := tce_has_key st2; tce_key := tce_key st2 |},
        match rv with TCPending src => TCThrow (wrap_ex src) | other => other end)).
Proof.
  split_and!.
  - intros Hno. unfold read_table_key. rewrite Hno. reflexivity.
  - unfold with_table_slot, read_table_key; simpl.
    destruct (inner_body _) as [st_ib r_ib]; simpl.
    destruct st0; simpl. split; reflexivity.
  - intros st1 a st2 rv Hrd Hf.
    unfold table_bind_return_eval.
    rewrite Hrd; simpl. rewrite Hf; simpl. reflexivity.
Qed.

Definition naive_with_table_slot {K V : Type}
    (k : K) (body : table_ce_state K -> table_ce_state K * table_ce_res V)
    (st : table_ce_state K) : table_ce_state K * table_ce_res V :=
  let st_in := {| tce_depth := S (tce_depth st);
                  tce_tracking := true;
                  tce_has_key := true;
                  tce_key := k |} in
  body st_in.

Definition unrestored_table_key_preserves_outer_statement : Prop :=
  forall (k_outer k_inner : Z) (st0 : table_ce_state Z),
    let outer_body (st_o : table_ce_state Z) :=
      let '(st_mid, _) := naive_with_table_slot k_inner (fun s => (s, TCVal 0%Z)) st_o in
      read_table_key 99 st_mid in
    (naive_with_table_slot k_outer outer_body st0).2 = TCVal k_outer.

(**md
**`W8`: Updating `tableKey` in place without restoring the saved `(hasTableKey, tableKey)` pair in `finally` causes a nested `memoTable` evaluation (`k_inner = 2`) to clobber the outer slot's `memoTable.key` (`k_outer = 1`).**
*)
Theorem unrestored_table_key_clobbers_outer_falsified :
  ~ unrestored_table_key_preserves_outer_statement.
Proof.
  intros H.
  specialize (H 1%Z 2%Z {| tce_depth := 0; tce_tracking := false; tce_has_key := false; tce_key := 0%Z |}).
  vm_compute in H. discriminate H.
Qed.

(** ** 6. Executable deterministic `MemoTable` scenario runner (for `Conformance/Check.v` and `Extract.v`) *)

(** Self-contained, list-backed deterministic interpreter of a graph of signals, a `MemoTable`, pure/owning
    memos, and effects — free of `Countable`/`gmap` functors so OCaml extraction in `Extract.v` stays completely
    inductive and functor-free! *)

Inductive mt_rule_expr :=
  | MREConst (c : Z)
  | MREKey
  | MRESig (sig_id : nat)
  | MREGet (key_expr : mt_rule_expr)
  | MREAdd (a b : mt_rule_expr)
  | MREMul (a b : mt_rule_expr)
  | MREMod2 (a : mt_rule_expr)
  | MREIfPos (cond t_br f_br : mt_rule_expr)
  | MREThrow (err : Z)
  | MREImpureCreate.

Inductive mt_cutoff_spec :=
  | MCSByComparer
  | MCSByStampId
  | MCSByStampMod10
  | MCSByStampConst0
  | MCSByStampThrowOn (bad_v err : Z).

Inductive mt_cycle_spec :=
  | MCYThrow
  | MCYRecoverConst (fallback : Z)
  | MCYRecoverKeyPlus (delta : Z).

Inductive mt_weigh_spec :=
  | MWUnit
  | MWValueClamp
  | MWThrowOn (bad_v err : Z).

Record mt_config := {
  mtc_max_weight : nat;
  mtc_max_dormant : nat;
  mtc_cutoff : mt_cutoff_spec;
  mtc_cycle : mt_cycle_spec;
  mtc_weigh : mt_weigh_spec;
  mtc_body : mt_rule_expr
}.

Inductive mt_op :=
  | MOpSetSignal (sig_id : nat) (v : Z)
  | MOpGet (k : Z)
  | MOpTryGet (k : Z)
  | MOpPureCallerGet (k : Z)
  | MOpEvict (k : Z)
  | MOpFlush
  | MOpBatch (ops : list mt_op)
  | MOpAddEffect (eff_id : nat) (expr : mt_rule_expr)
  | MOpDisposeTable.

Inductive mt_obs_item :=
  | MObsGet (k : Z) (res : outcome)
  | MObsEffectRun (eff_id : nat) (v : Z)
  | MObsSlotRuns (k : Z) (runs : nat)
  | MObsTableStats (slot_count resident_count total_weight : nat).

Record mt_rt_slot := {
  mrs_key : Z;
  mrs_fresh : freshness;
  mrs_payload : slot_payload;
  mrs_weight : nat;
  mrs_deps_sigs : list nat;
  mrs_deps_keys : list Z;
  mrs_obs_effs : list nat;
  mrs_obs_keys : list Z;
  mrs_runs : nat;
  mrs_pins : nat;
  mrs_active : bool
}.

Record mt_rt_eff := {
  mre_id : nat;
  mre_body : mt_rule_expr;
  mre_fresh : freshness;
  mre_deps_sigs : list nat;
  mre_deps_keys : list Z;
  mre_runs : nat
}.

Record mt_rt_state := {
  mrt_cfg : mt_config;
  mrt_disposed : bool;
  mrt_batch : nat;
  mrt_sigs : list (nat * Z);
  mrt_slots : list mt_rt_slot;
  mrt_lru : list Z;
  mrt_dormant : list Z;
  mrt_effs : list mt_rt_eff;
  mrt_trace : list mt_obs_item
}.

Fixpoint assoc_lookup_nat {A} (i : nat) (xs : list (nat * A)) : option A :=
  match xs with
  | [] => None
  | (i0, a) :: rest => if Nat.eqb i i0 then Some a else assoc_lookup_nat i rest
  end.

Fixpoint assoc_set_nat {A} (i : nat) (a : A) (xs : list (nat * A)) : list (nat * A) :=
  match xs with
  | [] => [(i, a)]
  | (i0, a0) :: rest => if Nat.eqb i i0 then (i, a) :: rest else (i0, a0) :: assoc_set_nat i a rest
  end.

Fixpoint find_rt_slot (k : Z) (xs : list mt_rt_slot) : option mt_rt_slot :=
  match xs with
  | [] => None
  | sl :: rest => if Z.eqb k (mrs_key sl) then Some sl else find_rt_slot k rest
  end.

Fixpoint upsert_rt_slot (sl : mt_rt_slot) (xs : list mt_rt_slot) : list mt_rt_slot :=
  match xs with
  | [] => [sl]
  | sl0 :: rest => if Z.eqb (mrs_key sl) (mrs_key sl0) then sl :: rest else sl0 :: upsert_rt_slot sl rest
  end.

Fixpoint delete_rt_slot (k : Z) (xs : list mt_rt_slot) : list mt_rt_slot :=
  match xs with
  | [] => []
  | sl0 :: rest => if Z.eqb k (mrs_key sl0) then rest else sl0 :: delete_rt_slot k rest
  end.

Fixpoint mem_nat (x : nat) (xs : list nat) : bool :=
  match xs with [] => false | y :: r => if Nat.eqb x y then true else mem_nat x r end.

Fixpoint mem_Z (x : Z) (xs : list Z) : bool :=
  match xs with [] => false | y :: r => if Z.eqb x y then true else mem_Z x r end.

Definition add_nodup_nat (x : nat) (xs : list nat) : list nat :=
  if mem_nat x xs then xs else xs ++ [x].

Definition add_nodup_Z (x : Z) (xs : list Z) : list Z :=
  if mem_Z x xs then xs else xs ++ [x].

Fixpoint remove_Z (x : Z) (xs : list Z) : list Z :=
  match xs with [] => [] | y :: r => if Z.eqb x y then remove_Z x r else y :: remove_Z x r end.

Definition touch_mru_Z (x : Z) (xs : list Z) : list Z :=
  x :: remove_Z x xs.

Definition eval_mt_stamp (cs : mt_cutoff_spec) (v : Z) : outcome :=
  match cs with
  | MCSByComparer => Ok 0%Z
  | MCSByStampId => Ok v
  | MCSByStampMod10 => Ok (Z.modulo v 10%Z)
  | MCSByStampConst0 => Ok 0%Z
  | MCSByStampThrowOn bad err => if Z.eqb v bad then Fail err else Ok v
  end.

Definition eval_mt_weigh (ws : mt_weigh_spec) (v : Z) : option (nat + Z) :=
  match ws with
  | MWUnit => Some (inl 1)
  | MWValueClamp => Some (inl (Z.to_nat (Z.max 0%Z v)))
  | MWThrowOn bad err => if Z.eqb v bad then Some (inr err) else Some (inl 1)
  end.

Fixpoint rt_total_weight (slots : list mt_rt_slot) (lru : list Z) : nat :=
  match lru with
  | [] => 0
  | k :: rest =>
    let w := match find_rt_slot k slots with Some sl => mrs_weight sl | None => 0 end in
    w + rt_total_weight slots rest
  end.

(**md
**Carrying a wrapped low word on admission and borrowing on eviction preserve the exact resident weight.**
*)
Theorem two_word_weight_carry_borrow (hi lo weight : nat) :
  lo < 2 ^ 64 -> weight < 2 ^ 64 ->
  let radix := 2 ^ 64 in
  (if Nat.ltb (lo + weight) radix then hi * radix + (lo + weight)
   else S hi * radix + (lo + weight - radix)) = hi * radix + lo + weight /\
  (weight <= hi * radix + lo ->
   (if Nat.ltb lo weight then (hi - 1) * radix + (radix + lo - weight)
    else hi * radix + (lo - weight)) = hi * radix + lo - weight).
Proof.
  generalize (2 ^ 64). intros radix Hlo Hw. cbv zeta.
  split.
  - destruct (Nat.ltb_spec (lo + weight) radix); simpl; lia.
  - intros Htotal. destruct (Nat.ltb_spec lo weight); [destruct hi|]; simpl in *; lia.
Qed.

(**md
**Comparing the two resident weight words to the budget gives the same eviction decision as the unbounded total.**
*)
Theorem two_word_weight_exceeds_budget (hi lo budget : nat) :
  lo < 2 ^ 64 -> budget < 2 ^ 64 ->
  ((0 < hi \/ budget < lo) <-> budget < hi * 2 ^ 64 + lo).
Proof.
  generalize (2 ^ 64). intros radix Hlo Hbudget.
  destruct hi as [|hi]; simpl; lia.
Qed.

Definition rt_evict_one_key (k : Z) (st : mt_rt_state) : mt_rt_state :=
  match find_rt_slot k (mrt_slots st) with
  | None => st
  | Some sl =>
    if negb (Nat.eqb (mrs_pins sl) 0) || mrs_active sl then st
    else
      let next_p :=
        match mrs_payload sl, mtc_cutoff (mrt_cfg st) with
        | SlotResident _ ms, MCSByComparer => SlotEvicted None
        | SlotResident _ ms, _ => SlotEvicted ms
        | p, _ => p
        end in
      let sl' := {| mrs_key := mrs_key sl; mrs_fresh := mrs_fresh sl; mrs_payload := next_p;
                    mrs_weight := 0; mrs_deps_sigs := mrs_deps_sigs sl; mrs_deps_keys := mrs_deps_keys sl;
                    mrs_obs_effs := mrs_obs_effs sl; mrs_obs_keys := mrs_obs_keys sl;
                    mrs_runs := mrs_runs sl; mrs_pins := mrs_pins sl; mrs_active := mrs_active sl |} in
      {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
         mrt_sigs := mrt_sigs st; mrt_slots := upsert_rt_slot sl' (mrt_slots st);
         mrt_lru := remove_Z k (mrt_lru st); mrt_dormant := mrt_dormant st;
         mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}
  end.

Fixpoint find_tail_evictable (slots : list mt_rt_slot) (lru : list Z) : option Z :=
  match lru with
  | [] => None
  | k :: rest =>
    match find_tail_evictable slots rest with
    | Some kv => Some kv
    | None =>
      match find_rt_slot k slots with
      | Some sl => if Nat.eqb (mrs_pins sl) 0 && negb (mrs_active sl) then Some k else None
      | None => Some k
      end
    end
  end.

Fixpoint rt_trim_lru (fuel : nat) (st : mt_rt_state) : mt_rt_state :=
  match fuel with
  | 0 => st
  | S f =>
    if Nat.ltb (mtc_max_weight (mrt_cfg st)) (rt_total_weight (mrt_slots st) (mrt_lru st)) then
      match find_tail_evictable (mrt_slots st) (mrt_lru st) with
      | None => st
      | Some kv => rt_trim_lru f (rt_evict_one_key kv st)
      end
    else st
  end.

Definition rt_retire_one_key (k : Z) (st : mt_rt_state) : mt_rt_state :=
  match find_rt_slot k (mrt_slots st) with
  | None =>
    {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
       mrt_sigs := mrt_sigs st; mrt_slots := mrt_slots st; mrt_lru := remove_Z k (mrt_lru st);
       mrt_dormant := remove_Z k (mrt_dormant st); mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}
  | Some sl =>
    if Nat.eqb (mrs_pins sl) 0 && negb (mrs_active sl) &&
       Nat.eqb (length (mrs_obs_effs sl)) 0 && Nat.eqb (length (mrs_obs_keys sl)) 0 then
      (* Unlink k from upstream slot observers *)
      let slots1 :=
        map (fun s0 =>
               {| mrs_key := mrs_key s0; mrs_fresh := mrs_fresh s0; mrs_payload := mrs_payload s0;
                  mrs_weight := mrs_weight s0; mrs_deps_sigs := mrs_deps_sigs s0;
                  mrs_deps_keys := mrs_deps_keys s0; mrs_obs_effs := mrs_obs_effs s0;
                  mrs_obs_keys := remove_Z k (mrs_obs_keys s0); mrs_runs := mrs_runs s0;
                  mrs_pins := mrs_pins s0; mrs_active := mrs_active s0 |})
          (delete_rt_slot k (mrt_slots st)) in
      {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
         mrt_sigs := mrt_sigs st; mrt_slots := slots1; mrt_lru := remove_Z k (mrt_lru st);
         mrt_dormant := remove_Z k (mrt_dormant st); mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}
    else st
  end.

Fixpoint find_tail_retirable (slots : list mt_rt_slot) (dorm : list Z) : option Z :=
  match dorm with
  | [] => None
  | k :: rest =>
    match find_tail_retirable slots rest with
    | Some kv => Some kv
    | None =>
      match find_rt_slot k slots with
      | Some sl =>
        if Nat.eqb (mrs_pins sl) 0 && negb (mrs_active sl) &&
           Nat.eqb (length (mrs_obs_effs sl)) 0 && Nat.eqb (length (mrs_obs_keys sl)) 0
        then Some k else None
      | None => Some k
      end
    end
  end.

Fixpoint rt_trim_dormant (fuel : nat) (st : mt_rt_state) : mt_rt_state :=
  match fuel with
  | 0 => st
  | S f =>
    if Nat.ltb (mtc_max_dormant (mrt_cfg st)) (length (mrt_dormant st)) then
      match find_tail_retirable (mrt_slots st) (mrt_dormant st) with
      | None => st
      | Some kv => rt_trim_dormant f (rt_retire_one_key kv st)
      end
    else st
  end.

Definition mark_eff_list_dirty (ids : list nat) (effs : list mt_rt_eff) : list mt_rt_eff :=
  map (fun ef =>
         if mem_nat (mre_id ef) ids then
           {| mre_id := mre_id ef; mre_body := mre_body ef; mre_fresh := Dirty;
              mre_deps_sigs := mre_deps_sigs ef; mre_deps_keys := mre_deps_keys ef; mre_runs := mre_runs ef |}
         else ef) effs.

Definition mark_eff_list_check (ids : list nat) (effs : list mt_rt_eff) : list mt_rt_eff :=
  map (fun ef =>
         if mem_nat (mre_id ef) ids then
           let fr' := match mre_fresh ef with Clean => Check | x => x end in
           {| mre_id := mre_id ef; mre_body := mre_body ef; mre_fresh := fr';
              mre_deps_sigs := mre_deps_sigs ef; mre_deps_keys := mre_deps_keys ef; mre_runs := mre_runs ef |}
         else ef) effs.

Fixpoint propagate_slot_check (fuel : nat) (obs_keys : list Z) (st : mt_rt_state) : mt_rt_state :=
  match fuel with
  | 0 => st
  | S f =>
    fold_left (fun acc ko =>
      match find_rt_slot ko (mrt_slots acc) with
      | None => acc
      | Some sl =>
        match mrs_fresh sl with
        | Clean =>
          let sl' := {| mrs_key := mrs_key sl; mrs_fresh := Check; mrs_payload := mrs_payload sl;
                        mrs_weight := mrs_weight sl; mrs_deps_sigs := mrs_deps_sigs sl;
                        mrs_deps_keys := mrs_deps_keys sl; mrs_obs_effs := mrs_obs_effs sl;
                        mrs_obs_keys := mrs_obs_keys sl; mrs_runs := mrs_runs sl;
                        mrs_pins := mrs_pins sl; mrs_active := mrs_active sl |} in
          let acc1 := {| mrt_cfg := mrt_cfg acc; mrt_disposed := mrt_disposed acc; mrt_batch := mrt_batch acc;
                         mrt_sigs := mrt_sigs acc; mrt_slots := upsert_rt_slot sl' (mrt_slots acc);
                         mrt_lru := mrt_lru acc; mrt_dormant := mrt_dormant acc;
                         mrt_effs := mark_eff_list_check (mrs_obs_effs sl) (mrt_effs acc);
                         mrt_trace := mrt_trace acc |} in
          propagate_slot_check f (mrs_obs_keys sl) acc1
        | _ => acc
      end
      end) obs_keys st
  end.

Definition propagate_slot_dirty (fuel : nat) (obs_effs : list nat) (obs_keys : list Z) (st : mt_rt_state)
    : mt_rt_state :=
  let st0 := {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
                mrt_sigs := mrt_sigs st; mrt_slots := mrt_slots st; mrt_lru := mrt_lru st;
                mrt_dormant := mrt_dormant st;
                mrt_effs := mark_eff_list_dirty obs_effs (mrt_effs st);
                mrt_trace := mrt_trace st |} in
  fold_left (fun acc ko =>
    match find_rt_slot ko (mrt_slots acc) with
    | None => acc
    | Some sl =>
      let sl' := {| mrs_key := mrs_key sl; mrs_fresh := Dirty; mrs_payload := mrs_payload sl;
                    mrs_weight := mrs_weight sl; mrs_deps_sigs := mrs_deps_sigs sl;
                    mrs_deps_keys := mrs_deps_keys sl; mrs_obs_effs := mrs_obs_effs sl;
                    mrs_obs_keys := mrs_obs_keys sl; mrs_runs := mrs_runs sl;
                    mrs_pins := mrs_pins sl; mrs_active := mrs_active sl |} in
      let acc1 := {| mrt_cfg := mrt_cfg acc; mrt_disposed := mrt_disposed acc; mrt_batch := mrt_batch acc;
                     mrt_sigs := mrt_sigs acc; mrt_slots := upsert_rt_slot sl' (mrt_slots acc);
                     mrt_lru := mrt_lru acc; mrt_dormant := mrt_dormant acc;
                     mrt_effs := mark_eff_list_check (mrs_obs_effs sl) (mrt_effs acc);
                     mrt_trace := mrt_trace acc |} in
      propagate_slot_check fuel (mrs_obs_keys sl) acc1
    end) obs_keys st0.

Definition rt_set_pin (k : Z) (delta : Z) (st : mt_rt_state) : mt_rt_state :=
  match find_rt_slot k (mrt_slots st) with
  | None => st
  | Some sl =>
    let p' := Z.to_nat (Z.max 0%Z (Z.of_nat (mrs_pins sl) + delta)) in
    let sl' := {| mrs_key := mrs_key sl; mrs_fresh := mrs_fresh sl; mrs_payload := mrs_payload sl;
                  mrs_weight := mrs_weight sl; mrs_deps_sigs := mrs_deps_sigs sl;
                  mrs_deps_keys := mrs_deps_keys sl; mrs_obs_effs := mrs_obs_effs sl;
                  mrs_obs_keys := mrs_obs_keys sl; mrs_runs := mrs_runs sl;
                  mrs_pins := p'; mrs_active := mrs_active sl |} in
    {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
       mrt_sigs := mrt_sigs st; mrt_slots := upsert_rt_slot sl' (mrt_slots st);
       mrt_lru := mrt_lru st; mrt_dormant := mrt_dormant st;
       mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}
  end.

Definition rt_link_slot_observer_key (src_k obs_k : Z) (st : mt_rt_state) : mt_rt_state :=
  match find_rt_slot src_k (mrt_slots st) with
  | None => st
  | Some sl =>
    let sl' := {| mrs_key := mrs_key sl; mrs_fresh := mrs_fresh sl; mrs_payload := mrs_payload sl;
                  mrs_weight := mrs_weight sl; mrs_deps_sigs := mrs_deps_sigs sl;
                  mrs_deps_keys := mrs_deps_keys sl; mrs_obs_effs := mrs_obs_effs sl;
                  mrs_obs_keys := add_nodup_Z obs_k (mrs_obs_keys sl); mrs_runs := mrs_runs sl;
                  mrs_pins := mrs_pins sl; mrs_active := mrs_active sl |} in
    {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
       mrt_sigs := mrt_sigs st; mrt_slots := upsert_rt_slot sl' (mrt_slots st);
       mrt_lru := mrt_lru st; mrt_dormant := remove_Z src_k (mrt_dormant st);
       mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}
  end.

Definition rt_detach_slot_from_keys (self_k : Z) (st : mt_rt_state) : mt_rt_state :=
  let slots' :=
    map (fun s0 =>
           let obs_k' := remove_Z self_k (mrs_obs_keys s0) in
           {| mrs_key := mrs_key s0; mrs_fresh := mrs_fresh s0; mrs_payload := mrs_payload s0;
              mrs_weight := mrs_weight s0; mrs_deps_sigs := mrs_deps_sigs s0;
              mrs_deps_keys := mrs_deps_keys s0; mrs_obs_effs := mrs_obs_effs s0;
              mrs_obs_keys := obs_k'; mrs_runs := mrs_runs s0;
              mrs_pins := mrs_pins s0; mrs_active := mrs_active s0 |}) (mrt_slots st) in
  {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
     mrt_sigs := mrt_sigs st; mrt_slots := slots'; mrt_lru := mrt_lru st;
     mrt_dormant := mrt_dormant st; mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}.

Fixpoint rt_eval_expr (fuel : nat) (self_key : Z) (e : mt_rule_expr)
    (d_sigs : list nat) (d_keys : list Z) (st : mt_rt_state)
    : mt_rt_state * outcome * list nat * list Z :=
  match fuel with
  | 0 => (st, Fail (-99)%Z, d_sigs, d_keys)
  | S f =>
    match e with
    | MREConst c => (st, Ok c, d_sigs, d_keys)
    | MREKey => (st, Ok self_key, d_sigs, d_keys)
    | MRESig sid =>
      let v := match assoc_lookup_nat sid (mrt_sigs st) with Some x => x | None => 0%Z end in
      (st, Ok v, add_nodup_nat sid d_sigs, d_keys)
    | MREThrow err => (st, Fail err, d_sigs, d_keys)
    | MREImpureCreate => (st, Fail pure_scope_failure, d_sigs, d_keys)
    | MREMod2 a =>
      let '(st1, ra, ds1, dk1) := rt_eval_expr f self_key a d_sigs d_keys st in
      match ra with
      | Ok va => (st1, Ok (Z.modulo va 2%Z), ds1, dk1)
      | Fail err => (st1, Fail err, ds1, dk1)
      end
    | MREAdd a b =>
      let '(st1, ra, ds1, dk1) := rt_eval_expr f self_key a d_sigs d_keys st in
      match ra with
      | Fail err => (st1, Fail err, ds1, dk1)
      | Ok va =>
        let '(st2, rb, ds2, dk2) := rt_eval_expr f self_key b ds1 dk1 st1 in
        match rb with
        | Ok vb => (st2, Ok (va + vb)%Z, ds2, dk2)
        | Fail err => (st2, Fail err, ds2, dk2)
        end
      end
    | MREMul a b =>
      let '(st1, ra, ds1, dk1) := rt_eval_expr f self_key a d_sigs d_keys st in
      match ra with
      | Fail err => (st1, Fail err, ds1, dk1)
      | Ok va =>
        let '(st2, rb, ds2, dk2) := rt_eval_expr f self_key b ds1 dk1 st1 in
        match rb with
        | Ok vb => (st2, Ok (va * vb)%Z, ds2, dk2)
        | Fail err => (st2, Fail err, ds2, dk2)
        end
      end
    | MREIfPos c tb fb =>
      let '(st1, rc, ds1, dk1) := rt_eval_expr f self_key c d_sigs d_keys st in
      match rc with
      | Fail err => (st1, Fail err, ds1, dk1)
      | Ok vc =>
        if (0 <? vc)%Z then rt_eval_expr f self_key tb ds1 dk1 st1
        else rt_eval_expr f self_key fb ds1 dk1 st1
      end
    | MREGet ke =>
      let '(st1, rk, ds1, dk1) := rt_eval_expr f self_key ke d_sigs d_keys st in
      match rk with
      | Fail err => (st1, Fail err, ds1, dk1)
      | Ok target_k =>
        let is_cyc :=
          match find_rt_slot target_k (mrt_slots st1) with
          | Some sl => mrs_active sl
          | None => false
          end in
        let '(st2, rget) := rt_get_slot f target_k st1 in
        let dk2 := if is_cyc then dk1 else add_nodup_Z target_k dk1 in
        (st2, rget, ds1, dk2)
      end
    end
  end

with rt_ensure_current (fuel : nat) (k : Z) (st : mt_rt_state) : mt_rt_state :=
  match fuel with
  | 0 => st
  | S f =>
    match find_rt_slot k (mrt_slots st) with
    | None =>
      let init_sl := {| mrs_key := k; mrs_fresh := Dirty; mrs_payload := SlotNonValue;
                        mrs_weight := 0; mrs_deps_sigs := []; mrs_deps_keys := [];
                        mrs_obs_effs := []; mrs_obs_keys := []; mrs_runs := 0;
                        mrs_pins := 1; mrs_active := false |} in
      let st_ins := {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
                       mrt_sigs := mrt_sigs st; mrt_slots := upsert_rt_slot init_sl (mrt_slots st);
                       mrt_lru := mrt_lru st; mrt_dormant := touch_mru_Z k (mrt_dormant st);
                       mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |} in
      let st_re := rt_recompute_slot f k true st_ins in
      rt_trim_dormant (S (length (mrt_dormant st_re))) (rt_set_pin k (-1)%Z st_re)
    | Some sl =>
      match mrs_fresh sl with
      | Clean => st
      | Check =>
        let st_walk := fold_left (fun acc dk => rt_ensure_current f dk acc) (mrs_deps_keys sl) st in
        match find_rt_slot k (mrt_slots st_walk) with
        | None => st_walk
        | Some sl_w =>
          match mrs_fresh sl_w with
          | Check =>
            let sl_cl := {| mrs_key := mrs_key sl_w; mrs_fresh := Clean; mrs_payload := mrs_payload sl_w;
                            mrs_weight := mrs_weight sl_w; mrs_deps_sigs := mrs_deps_sigs sl_w;
                            mrs_deps_keys := mrs_deps_keys sl_w; mrs_obs_effs := mrs_obs_effs sl_w;
                            mrs_obs_keys := mrs_obs_keys sl_w; mrs_runs := mrs_runs sl_w;
                            mrs_pins := mrs_pins sl_w; mrs_active := mrs_active sl_w |} in
            {| mrt_cfg := mrt_cfg st_walk; mrt_disposed := mrt_disposed st_walk; mrt_batch := mrt_batch st_walk;
               mrt_sigs := mrt_sigs st_walk; mrt_slots := upsert_rt_slot sl_cl (mrt_slots st_walk);
               mrt_lru := mrt_lru st_walk; mrt_dormant := mrt_dormant st_walk;
               mrt_effs := mrt_effs st_walk; mrt_trace := mrt_trace st_walk |}
          | Dirty => rt_recompute_slot f k true st_walk
          | Clean => st_walk
          end
        end
      | Dirty => rt_recompute_slot f k true st
      end
    end
  end

with rt_recompute_slot (fuel : nat) (k : Z) (count_run : bool) (st : mt_rt_state) : mt_rt_state :=
  match fuel with
  | 0 => st
  | S f =>
    match find_rt_slot k (mrt_slots st) with
    | None => st
    | Some sl0 =>
      let prev_p := mrs_payload sl0 in
      let runs' := if count_run then S (mrs_runs sl0) else mrs_runs sl0 in
      let sl_act := {| mrs_key := k; mrs_fresh := Clean; mrs_payload := prev_p;
                       mrs_weight := mrs_weight sl0; mrs_deps_sigs := []; mrs_deps_keys := [];
                       mrs_obs_effs := mrs_obs_effs sl0; mrs_obs_keys := mrs_obs_keys sl0;
                       mrs_runs := runs'; mrs_pins := S (mrs_pins sl0); mrs_active := true |} in
      let st_det := rt_detach_slot_from_keys k
                      {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
                         mrt_sigs := mrt_sigs st; mrt_slots := upsert_rt_slot sl_act (mrt_slots st);
                         mrt_lru := mrt_lru st; mrt_dormant := mrt_dormant st;
                         mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |} in
      let '(st_body, raw_res, ds, dk) := rt_eval_expr f k (mtc_body (mrt_cfg st_det)) [] [] st_det in
      let st_lnk := fold_left (fun acc src_k => rt_link_slot_observer_key src_k k acc) dk st_body in
      match find_rt_slot k (mrt_slots st_lnk) with
      | None => st_lnk
      | Some sl_post =>
        let finish_err (err : Z) :=
          let moved := match prev_p with SlotNonValue => false | _ => true end in
          let sl_err := {| mrs_key := k; mrs_fresh := Clean; mrs_payload := SlotNonValue;
                           mrs_weight := 0; mrs_deps_sigs := ds; mrs_deps_keys := dk;
                           mrs_obs_effs := mrs_obs_effs sl_post; mrs_obs_keys := mrs_obs_keys sl_post;
                           mrs_runs := mrs_runs sl_post; mrs_pins := pred (mrs_pins sl_post); mrs_active := false |} in
          let st_u := {| mrt_cfg := mrt_cfg st_lnk; mrt_disposed := mrt_disposed st_lnk; mrt_batch := mrt_batch st_lnk;
                         mrt_sigs := mrt_sigs st_lnk; mrt_slots := upsert_rt_slot sl_err (mrt_slots st_lnk);
                         mrt_lru := remove_Z k (mrt_lru st_lnk); mrt_dormant := mrt_dormant st_lnk;
                         mrt_effs := mrt_effs st_lnk; mrt_trace := mrt_trace st_lnk |} in
          if count_run then propagate_slot_dirty f (mrs_obs_effs sl_post) (mrs_obs_keys sl_post) st_u else st_u in
        match raw_res with
        | Fail err => finish_err err
        | Ok v =>
          match eval_mt_stamp (mtc_cutoff (mrt_cfg st_lnk)) v, eval_mt_weigh (mtc_weigh (mrt_cfg st_lnk)) v with
          | Fail err, _ | _, Some (inr err) => finish_err err
          | _, None => finish_err (-99)%Z
          | Ok st_val, Some (inl w_val) =>
            let ms_opt := match mtc_cutoff (mrt_cfg st_lnk) with MCSByComparer => None | _ => Some st_val end in
            let moved :=
              if negb count_run then
                match prev_p, ms_opt with
                | SlotEvicted (Some s0), Some s1 => negb (Z.eqb s1 s0)
                | _, _ => false
                end
              else
                match mtc_cutoff (mrt_cfg st_lnk), prev_p with
                | MCSByComparer, SlotResident v0 _ => negb (Z.eqb v v0)
                | MCSByComparer, _ => true
                | _, SlotResident _ (Some s0) | _, SlotEvicted (Some s0) => negb (Z.eqb st_val s0)
                | _, _ => true
                end in
            let oversized := Nat.ltb (mtc_max_weight (mrt_cfg st_lnk)) w_val in
            let final_p := if oversized then
                             match mtc_cutoff (mrt_cfg st_lnk) with MCSByComparer => SlotEvicted None | _ => SlotEvicted (Some st_val) end
                           else SlotResident v ms_opt in
            let final_w := if oversized then 0 else w_val in
            let lru' := if oversized then remove_Z k (mrt_lru st_lnk) else touch_mru_Z k (mrt_lru st_lnk) in
            let sl_ok := {| mrs_key := k; mrs_fresh := Clean; mrs_payload := final_p;
                            mrs_weight := final_w; mrs_deps_sigs := ds; mrs_deps_keys := dk;
                            mrs_obs_effs := mrs_obs_effs sl_post; mrs_obs_keys := mrs_obs_keys sl_post;
                            mrs_runs := mrs_runs sl_post; mrs_pins := pred (mrs_pins sl_post); mrs_active := false |} in
            let st_ok := {| mrt_cfg := mrt_cfg st_lnk; mrt_disposed := mrt_disposed st_lnk; mrt_batch := mrt_batch st_lnk;
                            mrt_sigs := mrt_sigs st_lnk; mrt_slots := upsert_rt_slot sl_ok (mrt_slots st_lnk);
                            mrt_lru := lru'; mrt_dormant := mrt_dormant st_lnk;
                            mrt_effs := mrt_effs st_lnk; mrt_trace := mrt_trace st_lnk |} in
            let st_tr := rt_trim_lru (S (length (mrt_lru st_ok))) st_ok in
            if moved then propagate_slot_dirty f (mrs_obs_effs sl_post) (mrs_obs_keys sl_post) st_tr else st_tr
          end
        end
      end
    end
  end

with rt_get_slot (fuel : nat) (k : Z) (st : mt_rt_state) : mt_rt_state * outcome :=
  if mrt_disposed st then (st, Fail disposed_table_failure)
  else
    match fuel with
    | 0 => (st, Fail (-99)%Z)
    | S f =>
      match find_rt_slot k (mrt_slots st) with
      | Some sl_pre =>
        if mrs_active sl_pre then
          match mtc_cycle (mrt_cfg st) with
          | MCYThrow => (st, Fail cycle_detected_failure)
          | MCYRecoverConst c => (st, Ok c)
          | MCYRecoverKeyPlus d => (st, Ok (k + d)%Z)
          end
        else
          let st_pin := rt_set_pin k 1%Z st in
          let st_cur := rt_ensure_current f k st_pin in
          match find_rt_slot k (mrt_slots st_cur) with
          | None => (rt_set_pin k (-1)%Z st_cur, Fail (-99)%Z)
          | Some sl_cur =>
            match mrs_payload sl_cur with
            | SlotResident v _ =>
              let st_t := {| mrt_cfg := mrt_cfg st_cur; mrt_disposed := mrt_disposed st_cur;
                             mrt_batch := mrt_batch st_cur; mrt_sigs := mrt_sigs st_cur;
                             mrt_slots := mrt_slots st_cur; mrt_lru := touch_mru_Z k (mrt_lru st_cur);
                             mrt_dormant := mrt_dormant st_cur; mrt_effs := mrt_effs st_cur;
                             mrt_trace := mrt_trace st_cur |} in
              (rt_set_pin k (-1)%Z st_t, Ok v)
            | SlotNonValue =>
              (rt_set_pin k (-1)%Z st_cur, Fail (-1)%Z)
            | SlotEvicted _ =>
              (* Oversized bypass or evicted Clean slot: compute value directly while pinned! *)
              let st_ref := rt_recompute_slot f k false st_cur in
              match find_rt_slot k (mrt_slots st_ref) with
              | Some sl_r =>
                match mrs_payload sl_r with
                | SlotResident v _ => (rt_set_pin k (-1)%Z st_ref, Ok v)
                | SlotNonValue => (rt_set_pin k (-1)%Z st_ref, Fail (-1)%Z)
                | SlotEvicted _ =>
                  (* Oversized item bypassed LRU: evaluate pure value once for return *)
                  let '(_, r_direct, _, _) := rt_eval_expr f k (mtc_body (mrt_cfg st_ref)) [] [] st_ref in
                  (rt_set_pin k (-1)%Z st_ref, r_direct)
                end
              | None => (rt_set_pin k (-1)%Z st_ref, Fail (-99)%Z)
              end
            end
          end
      | None =>
        (* Create missing slot and read *)
        let init_sl := {| mrs_key := k; mrs_fresh := Dirty; mrs_payload := SlotNonValue;
                          mrs_weight := 0; mrs_deps_sigs := []; mrs_deps_keys := [];
                          mrs_obs_effs := []; mrs_obs_keys := []; mrs_runs := 0;
                          mrs_pins := 1; mrs_active := false |} in
        let st_ins := {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
                         mrt_sigs := mrt_sigs st; mrt_slots := upsert_rt_slot init_sl (mrt_slots st);
                         mrt_lru := mrt_lru st; mrt_dormant := touch_mru_Z k (mrt_dormant st);
                         mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |} in
        let st_re := rt_recompute_slot f k true st_ins in
        let out_res :=
          match find_rt_slot k (mrt_slots st_re) with
          | Some sl_r =>
            match mrs_payload sl_r with
            | SlotResident v _ => Ok v
            | SlotNonValue => Fail (-1)%Z
            | SlotEvicted _ =>
              let '(_, rd, _, _) := rt_eval_expr f k (mtc_body (mrt_cfg st_re)) [] [] st_re in rd
            end
          | None => Fail (-99)%Z
          end in
        let st_unp := rt_set_pin k (-1)%Z st_re in
        (rt_trim_dormant (S (length (mrt_dormant st_unp))) st_unp, out_res)
      end
    end.

Definition rt_detach_eff (eid : nat) (st : mt_rt_state) : mt_rt_state :=
  let slots' :=
    map (fun s0 =>
           let oe' := List.filter (fun x => negb (Nat.eqb x eid)) (mrs_obs_effs s0) in
           let now_dorm := Nat.eqb (length oe') 0 && Nat.eqb (length (mrs_obs_keys s0)) 0 in
           {| mrs_key := mrs_key s0; mrs_fresh := mrs_fresh s0; mrs_payload := mrs_payload s0;
              mrs_weight := mrs_weight s0; mrs_deps_sigs := mrs_deps_sigs s0;
              mrs_deps_keys := mrs_deps_keys s0; mrs_obs_effs := oe';
              mrs_obs_keys := mrs_obs_keys s0; mrs_runs := mrs_runs s0;
              mrs_pins := mrs_pins s0; mrs_active := mrs_active s0 |}) (mrt_slots st) in
  {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
     mrt_sigs := mrt_sigs st; mrt_slots := slots'; mrt_lru := mrt_lru st;
     mrt_dormant := mrt_dormant st; mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}.

Definition rt_attach_eff_key (eid : nat) (k : Z) (st : mt_rt_state) : mt_rt_state :=
  match find_rt_slot k (mrt_slots st) with
  | None => st
  | Some sl =>
    let sl' := {| mrs_key := mrs_key sl; mrs_fresh := mrs_fresh sl; mrs_payload := mrs_payload sl;
                  mrs_weight := mrs_weight sl; mrs_deps_sigs := mrs_deps_sigs sl;
                  mrs_deps_keys := mrs_deps_keys sl; mrs_obs_effs := add_nodup_nat eid (mrs_obs_effs sl);
                  mrs_obs_keys := mrs_obs_keys sl; mrs_runs := mrs_runs sl;
                  mrs_pins := mrs_pins sl; mrs_active := mrs_active sl |} in
    {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
       mrt_sigs := mrt_sigs st; mrt_slots := upsert_rt_slot sl' (mrt_slots st);
       mrt_lru := mrt_lru st; mrt_dormant := remove_Z k (mrt_dormant st);
       mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}
  end.

Fixpoint find_rt_eff (eid : nat) (effs : list mt_rt_eff) : option mt_rt_eff :=
  match effs with
  | [] => None
  | ef :: rest => if Nat.eqb eid (mre_id ef) then Some ef else find_rt_eff eid rest
  end.

Fixpoint upsert_rt_eff (ef : mt_rt_eff) (effs : list mt_rt_eff) : list mt_rt_eff :=
  match effs with
  | [] => [ef]
  | ef0 :: rest => if Nat.eqb (mre_id ef) (mre_id ef0) then ef :: rest else ef0 :: upsert_rt_eff ef rest
  end.

Definition rt_run_one_effect (fuel : nat) (eid : nat) (st : mt_rt_state) : mt_rt_state :=
  match find_rt_eff eid (mrt_effs st) with
  | None => st
  | Some ef0 =>
    let st_chk :=
      match mre_fresh ef0 with
      | Check =>
        let st_w := fold_left (fun acc k => rt_ensure_current fuel k acc) (mre_deps_keys ef0) st in
        match find_rt_eff eid (mrt_effs st_w) with
        | Some efw =>
          match mre_fresh efw with
          | Check =>
            let ef_cl := {| mre_id := mre_id efw; mre_body := mre_body efw; mre_fresh := Clean;
                            mre_deps_sigs := mre_deps_sigs efw; mre_deps_keys := mre_deps_keys efw;
                            mre_runs := mre_runs efw |} in
            {| mrt_cfg := mrt_cfg st_w; mrt_disposed := mrt_disposed st_w; mrt_batch := mrt_batch st_w;
               mrt_sigs := mrt_sigs st_w; mrt_slots := mrt_slots st_w; mrt_lru := mrt_lru st_w;
               mrt_dormant := mrt_dormant st_w; mrt_effs := upsert_rt_eff ef_cl (mrt_effs st_w);
               mrt_trace := mrt_trace st_w |}
          | _ => st_w
          end
        | None => st_w
        end
      | _ => st
      end in
    match find_rt_eff eid (mrt_effs st_chk) with
    | None => st_chk
    | Some ef1 =>
      match mre_fresh ef1 with
      | Dirty =>
        let st_det := rt_detach_eff eid st_chk in
        let '(st_b, res, ds, dk) := rt_eval_expr fuel 0%Z (mre_body ef1) [] [] st_det in
        let st_att := fold_left (fun acc k => rt_attach_eff_key eid k acc) dk st_b in
        let out_v := match res with Ok v => v | Fail e => e end in
        let ef_done := {| mre_id := eid; mre_body := mre_body ef1; mre_fresh := Clean;
                          mre_deps_sigs := ds; mre_deps_keys := dk; mre_runs := S (mre_runs ef1) |} in
        {| mrt_cfg := mrt_cfg st_att; mrt_disposed := mrt_disposed st_att; mrt_batch := mrt_batch st_att;
           mrt_sigs := mrt_sigs st_att; mrt_slots := mrt_slots st_att; mrt_lru := mrt_lru st_att;
           mrt_dormant := mrt_dormant st_att; mrt_effs := upsert_rt_eff ef_done (mrt_effs st_att);
           mrt_trace := mrt_trace st_att ++ [MObsEffectRun eid out_v] |}
      | _ => st_chk
      end
    end
  end.

Definition rt_flush (fuel : nat) (st : mt_rt_state) : mt_rt_state :=
  if negb (Nat.eqb (mrt_batch st) 0) then st
  else
    let eids := map mre_id (mrt_effs st) in
    fold_left (fun acc eid => rt_run_one_effect fuel eid acc) eids st.

Fixpoint rt_exec_op (fuel : nat) (op : mt_op) (st : mt_rt_state) : mt_rt_state :=
  match fuel with
  | 0 => st
  | S f =>
    match op with
    | MOpSetSignal sid v =>
      let same :=
        match assoc_lookup_nat sid (mrt_sigs st) with
        | Some cur => Z.eqb cur v
        | None => false
        end in
      if same then st
      else
        let sigs' := assoc_set_nat sid v (mrt_sigs st) in
        let hit_slots := List.filter (fun sl => mem_nat sid (mrs_deps_sigs sl)) (mrt_slots st) in
        let slots1 :=
          map (fun sl =>
                 if mem_nat sid (mrs_deps_sigs sl) then
                   {| mrs_key := mrs_key sl; mrs_fresh := Dirty; mrs_payload := mrs_payload sl;
                      mrs_weight := mrs_weight sl; mrs_deps_sigs := mrs_deps_sigs sl;
                      mrs_deps_keys := mrs_deps_keys sl; mrs_obs_effs := mrs_obs_effs sl;
                      mrs_obs_keys := mrs_obs_keys sl; mrs_runs := mrs_runs sl;
                      mrs_pins := mrs_pins sl; mrs_active := mrs_active sl |}
                 else sl) (mrt_slots st) in
        let effs1 :=
          fold_left (fun acc sl => mark_eff_list_check (mrs_obs_effs sl) acc) hit_slots (mrt_effs st) in
        let effs2 :=
          map (fun ef =>
                 if mem_nat sid (mre_deps_sigs ef) then
                   {| mre_id := mre_id ef; mre_body := mre_body ef; mre_fresh := Dirty;
                      mre_deps_sigs := mre_deps_sigs ef; mre_deps_keys := mre_deps_keys ef;
                      mre_runs := mre_runs ef |}
                 else ef) effs1 in
        let st1 := {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
                      mrt_sigs := sigs'; mrt_slots := slots1; mrt_lru := mrt_lru st;
                      mrt_dormant := mrt_dormant st; mrt_effs := effs2; mrt_trace := mrt_trace st |} in
        let st2 := fold_left (fun acc sl => propagate_slot_check f (mrs_obs_keys sl) acc) hit_slots st1 in
        rt_flush f st2
    | MOpGet k | MOpTryGet k | MOpPureCallerGet k =>
      let '(st1, res) := rt_get_slot f k st in
      {| mrt_cfg := mrt_cfg st1; mrt_disposed := mrt_disposed st1; mrt_batch := mrt_batch st1;
         mrt_sigs := mrt_sigs st1; mrt_slots := mrt_slots st1; mrt_lru := mrt_lru st1;
         mrt_dormant := mrt_dormant st1; mrt_effs := mrt_effs st1;
         mrt_trace := mrt_trace st1 ++ [MObsGet k res] |}
    | MOpEvict k =>
      rt_evict_one_key k st
    | MOpFlush =>
      rt_flush f st
    | MOpBatch ops =>
      let st_in := {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := S (mrt_batch st);
                      mrt_sigs := mrt_sigs st; mrt_slots := mrt_slots st; mrt_lru := mrt_lru st;
                      mrt_dormant := mrt_dormant st; mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |} in
      let st_mid := fold_left (fun acc sub => rt_exec_op f sub acc) ops st_in in
      let st_out := {| mrt_cfg := mrt_cfg st_mid; mrt_disposed := mrt_disposed st_mid;
                       mrt_batch := pred (mrt_batch st_mid); mrt_sigs := mrt_sigs st_mid;
                       mrt_slots := mrt_slots st_mid; mrt_lru := mrt_lru st_mid;
                       mrt_dormant := mrt_dormant st_mid; mrt_effs := mrt_effs st_mid;
                       mrt_trace := mrt_trace st_mid |} in
      rt_flush f st_out
    | MOpAddEffect eid body =>
      let ef := {| mre_id := eid; mre_body := body; mre_fresh := Dirty;
                   mre_deps_sigs := []; mre_deps_keys := []; mre_runs := 0 |} in
      let st1 := {| mrt_cfg := mrt_cfg st; mrt_disposed := mrt_disposed st; mrt_batch := mrt_batch st;
                    mrt_sigs := mrt_sigs st; mrt_slots := mrt_slots st; mrt_lru := mrt_lru st;
                    mrt_dormant := mrt_dormant st; mrt_effs := upsert_rt_eff ef (mrt_effs st);
                    mrt_trace := mrt_trace st |} in
      rt_flush f st1
    | MOpDisposeTable =>
      (* Ruling R3: passive teardown — clears all slots, LRU, dormant ring; triggers ZERO effect flushes! *)
      {| mrt_cfg := mrt_cfg st; mrt_disposed := true; mrt_batch := mrt_batch st;
         mrt_sigs := mrt_sigs st; mrt_slots := []; mrt_lru := [];
         mrt_dormant := []; mrt_effs := mrt_effs st; mrt_trace := mrt_trace st |}
    end
  end.

Definition mt_observed (fuel : nat) (cfg : mt_config) (init_sigs : list (nat * Z)) (ops : list mt_op)
    : list mt_obs_item :=
  let st0 := {| mrt_cfg := cfg; mrt_disposed := false; mrt_batch := 0;
                mrt_sigs := init_sigs; mrt_slots := []; mrt_lru := [];
                mrt_dormant := []; mrt_effs := []; mrt_trace := [] |} in
  let st_end := fold_left (fun acc op => rt_exec_op fuel op acc) ops st0 in
  let resident_cnt :=
    length (List.filter (fun sl => match mrs_payload sl with SlotResident _ _ => true | _ => false end)
              (mrt_slots st_end)) in
  mrt_trace st_end ++
  [MObsTableStats (length (mrt_slots st_end)) resident_cnt (rt_total_weight (mrt_slots st_end) (mrt_lru st_end))].
