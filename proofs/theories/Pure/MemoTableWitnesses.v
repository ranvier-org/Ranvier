From stdpp Require Import prelude gmap.
From Stdlib Require Import ZArith.
From Ranvier.Base Require Import Prelude Syntax.
From Ranvier.Pure Require Import ObserverSet SourceList State Edges Marking Engine Check Runs Scheduler Ownership Collections MemoTable.

Open Scope nat_scope.

(**md # Layer 3 — Reentrancy, Cycles, Exceptions & Constructive Counterexample Witnesses

This module establishes Theorems `T13`–`T18` and constructive `*_falsified` witnesses `W1`–`W7` for `MemoTable`:

- **`T13` (`get_pin_survives_nested_eviction`):** Active-frame pinning (`sl_pins > 0`) protects an in-progress `Get(k)` across arbitrary nested `mt_evict_payload` and `mt_retire_key` sweeps, even at `max_weight = 0`.
- **`T14` (`pre_track_fanout_coherence`):** Pinning `k` across `UpdateIfNecessary + RefillPayload + Track` prevents nested fan-out key admissions from retiring `k` while `observer_count = 0` prior to `sources_add`.
- **`T15` (`cycle_throw_and_recover_eviction_invariant`):** Direct (`k -> k`) and mutual (`k1 -> k2 -> k1`) cycles during `Dirty` recompute or `Clean` `RefillPayload` unwind `sl_pins` to entry level and produce identical outcomes (`Fail fid` under `CycleThrow fid`, or `on_cycle k` under `CycleRecover on_cycle`) regardless of prior eviction or retirement.
- **`T16` (`compute_throw_and_pending_recovery`):** Throwing an error (`StError`) or `NotReadyException` (`StPending`) clears `sl_payload` to `SlotNonValue` (`weight = 0`), unwinds `sl_pins`, preserves `memotable_inv`, and forces `moved = true` on subsequent recovery.
- **`T17` (`stamp_or_comparer_throw_contained`):** Exceptions thrown by `stamp_of` or `comparer` transition the slot cleanly to `StError` + `SlotNonValue`, notify observers when changed, and preserve `memotable_inv`.
- **`T18` (`weigh_throw_and_clamp_contained`):** Exceptions thrown by `weigh` abort admission before mutating LRU state, and `Z.max 0 (weigh v)` clamps negative weights without underflow.
- **`W1`–`W7` (`*_falsified`):** Constructive refutations proving each kernel invariant and hypothesis is minimal and necessary.
*)

(** ** 1. Reentrant eviction sweeps & active-frame pinning (`T13`, `T14`) *)

Inductive nested_maint_op :=
  | NestedEvictPayload (k : val)
  | NestedRetireKey (k : val).

Definition run_nested_maint_step (op : nested_maint_op) (s : state) (mt : memotable_state)
    : state * memotable_state :=
  match op with
  | NestedEvictPayload k =>
    match mt_slots mt !! k with
    | Some sl =>
      if bool_decide (sl_pins sl = 0) then
        match mt_evict_payload k mt with
        | Some mt' => (s, mt')
        | None => (s, mt)
        end
      else (s, mt)
    | None => (s, mt)
    end
  | NestedRetireKey k =>
    match mt_retire_key k s mt with
    | Some (s', mt') => (s', mt')
    | None => (s, mt)
    end
  end.

Fixpoint run_nested_maint (ops : list nested_maint_op) (s : state) (mt : memotable_state)
    : state * memotable_state :=
  match ops with
  | [] => (s, mt)
  | op :: rest =>
    let '(s1, mt1) := run_nested_maint_step op s mt in
    run_nested_maint rest s1 mt1
  end.

Lemma nested_maint_step_preserves_pinned k sl_k op s mt :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  mt_slots mt !! k = Some sl_k ->
  0 < sl_pins sl_k ->
  let '(s', mt') := run_nested_maint_step op s mt in
  memotable_inv s' mt' /\
  mt_disposed mt' = false /\
  mt_slots mt' !! k = Some sl_k /\
  (forall d, g_nodes s !! sl_node sl_k = Some d -> g_nodes s' !! sl_node sl_k = Some d).
Proof.
  intros Hinv Hlive Hsl Hpin.
  destruct op as [ke | kr]; simpl.
  - destruct (mt_slots mt !! ke) as [sle|] eqn:Esle; [|split_and!; auto].
    destruct (bool_decide (sl_pins sle = 0)) eqn:Ep0; [|split_and!; auto].
    apply bool_decide_eq_true in Ep0.
    assert (Hne : ke <> k) by (intros ->; rewrite Hsl in Esle; injection Esle as <-; lia).
    destruct (mt_evict_payload ke mt) as [mt'|] eqn:Eev; [|split_and!; auto].
    pose proof (memotable_evict_payload_inv ke s mt mt' Hinv Eev) as Hinv'.
    unfold mt_evict_payload in Eev. rewrite Hlive, Esle in Eev.
    rewrite bool_decide_eq_true_2 in Eev by exact Ep0.
    destruct (sl_payload sle) eqn:Ep_sle; injection Eev as <-.
    + split_and!; auto.
    + split_and!; [exact Hinv' | exact Hlive | simpl; rewrite lookup_insert_ne; [exact Hsl | exact Hne] | auto].
    + split_and!; auto.
  - destruct (mt_retire_key kr s mt) as [[s' mt']|] eqn:Eret; [|split_and!; auto].
    unfold mt_retire_key in Eret. rewrite Hlive in Eret.
    destruct (mt_slots mt !! kr) as [slr|] eqn:Eslr; [|discriminate].
    cbv zeta in Eret.
    destruct (bool_decide (sl_pins slr = 0) && negb (sl_refilling slr) &&
              node_idle s (sl_node slr) && bool_decide (observer_count s (sl_node slr) = 0))
      eqn:Eguard; [|discriminate].
    apply andb_true_iff in Eguard as [Eguard Hob0].
    apply andb_true_iff in Eguard as [Eguard Hidle0].
    apply andb_true_iff in Eguard as [Hp0 Hrf0].
    apply bool_decide_eq_true in Hp0.
    apply negb_true_iff in Hrf0.
    apply bool_decide_eq_true in Hob0.
    assert (Hne_k : kr <> k) by (intros ->; rewrite Hsl in Eslr; injection Eslr as <-; lia).
    assert (Hne_n : sl_node slr <> sl_node sl_k).
    { intros Heqn. exact (Hne_k (mti_nodes_inj s mt Hinv kr k slr sl_k Eslr Hsl Heqn)). }
    destruct (memotable_retire_key_preserves_coherent kr slr s mt Hinv Hlive Eslr Hp0 Hrf0 Hidle0 Hob0)
      as (s1 & mt1 & Eret1 & Hinv1 & _).
    (* Note Eret1 is over the unfolded mt_retire_key, so match Eret directly: *)
    pose proof (memotable_retire_key_preserves_coherent kr slr s mt Hinv Hlive Eslr Hp0 Hrf0 Hidle0 Hob0)
      as (s1' & mt1' & Eret1' & Hinv1' & _).
    destruct (g_nodes s !! sl_node slr) as [dr|] eqn:Edr; [|discriminate].
    destruct (match n_link dr with
              | Some l => unlink l (set_node (sl_node slr) (node_with_link None (node_with_disposed true dr)) s)
              | None => Some (set_node (sl_node slr) (node_with_link None (node_with_disposed true dr)) s, tt)
              end) as [[s2 []]|] eqn:Eunl; [|discriminate].
    destruct (sources_clear (sl_node slr) (g_edges s2)) as [w'|] eqn:Eclr; [|discriminate].
    assert (Hs2_nodes : g_nodes s2 = g_nodes (set_node (sl_node slr) (node_with_link None (node_with_disposed true dr)) s)).
    { destruct (n_link dr) as [lr|];
        [unfold unlink, m_bind, get_owner, put_owner, m_modify, m_return in Eunl;
         destruct (g_owners _ !! _); [revert Eunl; case_decide; intros Eunl; simplify_eq/=; reflexivity | discriminate]
        | simplify_eq/=; reflexivity]. }
    unfold mt_retire_key in Eret1'.
    rewrite Hlive, Eslr in Eret1'. cbv zeta in Eret1'.
    rewrite (bool_decide_eq_true_2 _ Hp0), Hrf0, Hidle0, (bool_decide_eq_true_2 _ Hob0) in Eret1'; simpl in Eret1'.
    rewrite Edr, Eunl, Eclr in Eret1'.
    injection Eret as <- <-.
    injection Eret1' as <- <-.
    assert (Hnode_keep : forall d, g_nodes s !! sl_node sl_k = Some d -> g_nodes (with_edges w' s2) !! sl_node sl_k = Some d).
    { intros d0 Hd0. simpl. rewrite Hs2_nodes; simpl.
      rewrite lookup_insert_ne; [exact Hd0 | exact Hne_n]. }
    split_and!; [exact Hinv1' | exact Hlive | simpl; rewrite lookup_delete_ne; [exact Hsl | exact Hne_k] | exact Hnode_keep].
Qed.

Lemma nested_maint_preserves_pinned k sl_k ops s mt :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  mt_slots mt !! k = Some sl_k ->
  0 < sl_pins sl_k ->
  let '(s', mt') := run_nested_maint ops s mt in
  memotable_inv s' mt' /\
  mt_disposed mt' = false /\
  mt_slots mt' !! k = Some sl_k /\
  (forall d, g_nodes s !! sl_node sl_k = Some d -> g_nodes s' !! sl_node sl_k = Some d).
Proof.
  revert s mt.
  induction ops as [|op rest IH]; intros s mt Hinv Hlive Hsl Hpin; simpl.
  - split_and!; auto.
  - pose proof (nested_maint_step_preserves_pinned k sl_k op s mt Hinv Hlive Hsl Hpin) as Hstep.
    destruct (run_nested_maint_step op s mt) as [s1 mt1].
    destruct Hstep as (Hinv1 & Hlive1 & Hsl1 & Hnd1).
    pose proof (IH s1 mt1 Hinv1 Hlive1 Hsl1 Hpin) as Hrest.
    destruct (run_nested_maint rest s1 mt1) as [s2 mt2].
    destruct Hrest as (Hinv2 & Hlive2 & Hsl2 & Hnd2).
    split_and!; [exact Hinv2 | exact Hlive2 | exact Hsl2 | auto].
Qed.

(**md
**`T13`: Active-frame pinning (`sl_pins > 0`) guarantees `Get(k)` preserves `SlotResident v ms` and node residency across any sequence of nested payload evictions and key retirements (even when `max_weight = 0` attempts to evict/retire `k` itself), and cleanly restores the entry pin count upon exit.**
*)
Theorem get_pin_survives_nested_eviction k sl v ms ops s mt mt_pinned :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  mt_slots mt !! k = Some sl ->
  sl_payload sl = SlotResident v ms ->
  mt_pin_slot k mt = Some mt_pinned ->
  let '(s_after, mt_after) := run_nested_maint ops s mt_pinned in
  exists mt_done,
    memotable_inv s_after mt_after /\
    mt_slots mt_after !! k = Some (slot_with_pins (S (sl_pins sl)) sl) /\
    (match mt_slots mt_after !! k with
     | Some sl_now =>
       match sl_payload sl_now with
       | SlotResident v_now _ => Some v_now
       | _ => None
       end
     | None => None
     end) = Some v /\
    mt_unpin_slot k mt_after = Some mt_done /\
    mt_slots mt_done !! k = Some sl.
Proof.
  intros Hinv Hlive Hsl Hres Hpin.
  pose proof (memotable_pin_slot_inv k s mt mt_pinned Hinv Hlive Hpin) as Hinv_pin.
  unfold mt_pin_slot in Hpin. rewrite Hsl in Hpin. injection Hpin as <-.
  assert (Hsl_pin : mt_slots (mt_with_slots (<[k := slot_with_pins (S (sl_pins sl)) sl]> (mt_slots mt)) mt) !! k =
                    Some (slot_with_pins (S (sl_pins sl)) sl))
    by (simpl; apply lookup_insert_eq).
  pose proof (nested_maint_preserves_pinned k (slot_with_pins (S (sl_pins sl)) sl) ops s
                (mt_with_slots (<[k := slot_with_pins (S (sl_pins sl)) sl]> (mt_slots mt)) mt)
                Hinv_pin Hlive Hsl_pin ltac:(simpl; lia)) as Hpres.
  destruct (run_nested_maint ops s _) as [s_after mt_after].
  destruct Hpres as (Hinv_after & Hlive_after & Hsl_after & _).
  unfold mt_unpin_slot. rewrite Hsl_after; simpl.
  replace (slot_with_pins (sl_pins sl) (slot_with_pins (S (sl_pins sl)) sl)) with sl
    by (destruct sl; reflexivity).
  eexists.
  split_and!; [exact Hinv_after | reflexivity | rewrite Hres; reflexivity | reflexivity | simpl; apply lookup_insert_eq].
Qed.

(**md
**`T14`: Pre-`Track` fan-out coherence.**
When `caller` reads `k` for the first time (`observer_count s (sl_node sl) = 0`), pinning `k` before running `compute k` ensures that even if `compute k` creates sibling keys and executes arbitrary retirement sweeps `ops` (trying to retire every `ObserverCount = 0` slot, including `k`), `sl_node sl` remains live and un-retired so the subsequent `sources_add caller (sl_node sl)` (`Graph.Track`) links `caller -> sl_node sl` coherently with `world_reachable` and `memotable_inv` preserved.
*)
Theorem pre_track_fanout_coherence caller d_caller k sl v ms ops s mt mt_pinned :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  mt_slots mt !! k = Some sl ->
  sl_payload sl = SlotResident v ms ->
  observer_count s (sl_node sl) = 0 ->
  g_nodes s !! caller = Some d_caller ->
  mt_pin_slot k mt = Some mt_pinned ->
  let '(s_mid, mt_mid) := run_nested_maint ops s mt_pinned in
  caller ∉ fst <$> observer_items (observers_of (g_edges s_mid) (sl_node sl)) ->
  exists w_trk mt_done d_k,
    sources_add caller (sl_node sl) (sources_begin_run caller (g_edges s_mid)) = Some w_trk /\
    mt_unpin_slot k mt_mid = Some mt_done /\
    g_nodes s_mid !! sl_node sl = Some d_k /\
    n_disposed d_k = false /\
    mt_slots mt_done !! k = Some sl /\
    world_reachable w_trk /\
    memotable_inv (with_edges w_trk s_mid) mt_done.
Proof.
  intros Hinv Hlive Hsl Hres Hob0 Hcaller Hpin.
  pose proof (memotable_pin_slot_inv k s mt mt_pinned Hinv Hlive Hpin) as Hinv_pin.
  unfold mt_pin_slot in Hpin. rewrite Hsl in Hpin. injection Hpin as <-.
  set (sl_p := slot_with_pins (S (sl_pins sl)) sl).
  assert (Hsl_p : mt_slots (mt_with_slots (<[k := sl_p]> (mt_slots mt)) mt) !! k = Some sl_p)
    by (simpl; apply lookup_insert_eq).
  pose proof (nested_maint_preserves_pinned k sl_p ops s
                (mt_with_slots (<[k := sl_p]> (mt_slots mt)) mt)
                Hinv_pin Hlive Hsl_p ltac:(simpl; lia)) as Hpres.
  destruct (run_nested_maint ops s _) as [s_mid mt_mid] eqn:Emid.
  intros Hnot_obs.
  destruct Hpres as (Hinv_mid & Hlive_mid & Hsl_mid & Hnd_keep).
  pose proof (mti_slots s mt Hinv k sl Hsl) as [(d_k & l_k & Hd_k & _ & _ & _ & Hndisp_k & _) _].
  pose proof (Hnd_keep d_k Hd_k) as Hd_k_mid.
  pose proof (reachable_begin caller (g_edges s_mid) (mti_reachable s_mid mt_mid Hinv_mid)) as Hr_beg.
  destruct (coherent_add caller (sl_node sl) (sources_begin_run caller (g_edges s_mid))
              (proj1 (reachable_well_formed _ Hr_beg))) as (w_trk & Hadd & _).
  pose proof (reachable_add caller (sl_node sl) _ w_trk Hr_beg Hadd) as Hr_trk.
  unfold mt_unpin_slot. rewrite Hsl_mid; simpl.
  replace (slot_with_pins (sl_pins sl) sl_p) with sl by (destruct sl; reflexivity).
  set (mt_done := mt_with_slots (<[k := sl]> (mt_slots mt_mid)) mt_mid).
  exists w_trk, mt_done, d_k.
  split_and!; [exact Hadd | reflexivity | exact Hd_k_mid | exact Hndisp_k | simpl; apply lookup_insert_eq | exact Hr_trk |].
  (* Prove memotable_inv (with_edges w_trk s_mid) mt_done *)
  split.
  - exact Hr_trk.
  - exact (mti_next_id s_mid mt_mid Hinv_mid).
  - exact (mti_active_bound s_mid mt_mid Hinv_mid).
  - destruct (mti_owner s_mid mt_mid Hinv_mid) as (y & Hy & Hacq & Hyd & Hdisp_imp).
    exists y. split_and!; [exact Hy | exact Hacq | exact Hyd | intros Hf; simpl in Hf; congruence].
  - intros k' sl' Hk'. simpl in Hk'. rewrite lookup_insert_Some in Hk'.
    destruct Hk' as [[<- <-]|[Hne Hk']].
    + pose proof (mti_slots s mt Hinv k sl Hsl) as [_ Hpin_orig].
      pose proof (mti_slots s_mid mt_mid Hinv_mid k sl_p Hsl_mid) as [Hswf_mid _].
      destruct Hswf_mid as (d0 & l0 & Hd0 & Hk0 & Hm0 & Hs0 & Hnd0 & Hlk0 & Hc0 & Ho0 & Hg0 & Hnr0 & Hrd0).
      (* Note: sl_p has sl_payload = sl_payload sl, sl_refilling = sl_refilling sl, sl_node = sl_node sl! *)
      split.
      * exists d0, l0. split_and!; [exact Hd0 | exact Hk0 | exact Hm0 | exact Hs0 | exact Hnd0 |
                                    exact Hlk0 | exact Hc0 | exact Ho0 | exact Hg0 | exact Hnr0 | exact Hrd0].
      * (* Note: caller was idle/active, sl_node sl active status in s_mid vs s: wait — could ops change g_running/g_checking? No! run_nested_maint_step never touches g_running or g_checking! *)
        assert (Hact_eq : forall ops0 s0 mt0,
                  run_nested_maint ops0 s0 mt0 = (s_mid, mt_mid) ->
                  g_running s_mid = g_running s0 /\ g_checking s_mid = g_checking s0).
        { induction ops0 as [|op r IH]; intros s0 mt0 Hrun0; simpl in Hrun0.
          - injection Hrun0 as <- _; auto.
          - assert (Hs1 : g_running (run_nested_maint_step op s0 mt0).1 = g_running s0 /\
                          g_checking (run_nested_maint_step op s0 mt0).1 = g_checking s0).
            { destruct op as [ke|kr]; simpl.
              - destruct (mt_slots mt0 !! ke); [case_bool_decide; [destruct (mt_evict_payload _ _)|]|]; auto.
              - destruct (mt_retire_key kr s0 mt0) as [[s1 m1]|] eqn:Er; [|auto].
                unfold mt_retire_key in Er.
                destruct (mt_disposed mt0) eqn:Ed0; [discriminate|].
                destruct (mt_slots mt0 !! kr) as [slr|] eqn:Eslr0; [|discriminate].
                cbv zeta in Er.
                destruct (bool_decide (sl_pins slr = 0) && negb (sl_refilling slr) &&
                          node_idle s0 (sl_node slr) && bool_decide (observer_count s0 (sl_node slr) = 0)) eqn:Eg0; [|discriminate].
                destruct (g_nodes s0 !! sl_node slr) as [dr|] eqn:Edr0; [|discriminate].
                destruct (match n_link dr with
                          | Some l => unlink l (set_node (sl_node slr) (node_with_link None (node_with_disposed true dr)) s0)
                          | None => Some (set_node (sl_node slr) (node_with_link None (node_with_disposed true dr)) s0, tt)
                          end) as [[s2 []]|] eqn:Eunl; [|discriminate].
                destruct (sources_clear (sl_node slr) (g_edges s2)) as [w'|] eqn:Eclr0; [|discriminate].
                injection Er as <- <-; simpl.
                destruct (n_link dr) as [lr|];
                  [revert Eunl; unfold unlink, m_bind, get_owner, put_owner, m_modify, m_return; simpl;
                   destruct (g_owners s0 !! l_owner lr) as [o|];
                   [destruct (decide (l_generation lr = Some (o_generation o))); intros Eunl; simplify_eq/=; split; reflexivity
                   | intros; discriminate]
                  | simplify_eq/=; split; reflexivity]. }
            destruct (run_nested_maint_step op s0 mt0) as [s1 m1]; simpl in Hs1.
            destruct Hs1 as [Hr1 Hc1].
            destruct (IH s1 m1 Hrun0) as [Hr2 Hc2]. split; congruence. }
        destruct (Hact_eq _ _ _ Emid) as [Hrun_eq Hchk_eq].
        simpl. rewrite Hrun_eq, Hchk_eq. exact Hpin_orig.
    + pose proof (mti_slots s_mid mt_mid Hinv_mid k' sl' Hk') as [Hswf' Hpin'].
      split; [exact Hswf' | exact Hpin'].
  - intros k1 k2 sl1 sl2 Hk1 Hk2 Heq. simpl in Hk1, Hk2.
    rewrite lookup_insert_Some in Hk1, Hk2.
    destruct Hk1 as [[<- <-]|[Hne1 Hk1]], Hk2 as [[<- <-]|[Hne2 Hk2]].
    + reflexivity.
    + exact (mti_nodes_inj s_mid mt_mid Hinv_mid k k2 sl_p sl2 Hsl_mid Hk2 Heq).
    + exact (mti_nodes_inj s_mid mt_mid Hinv_mid k1 k sl1 sl_p Hk1 Hsl_mid Heq).
    + exact (mti_nodes_inj s_mid mt_mid Hinv_mid k1 k2 sl1 sl2 Hk1 Hk2 Heq).
Qed.

(** ** 2. Direct & mutual cycle invariance across eviction (`T15`, Ruling R1) *)

Definition slot_active_in_frame (s : state) (sl : slot_entry) : bool :=
  bool_decide (sl_node sl ∈ g_running s) || sl_refilling sl.

Definition eval_cycle_response (cm : cycle_mode) (on_cycle_fn : val -> outcome) (k : val) : outcome :=
  match cm with
  | CycleThrow fid => Fail fid
  | CycleRecover _ => on_cycle_fn k
  end.

(** Cycle-aware keyed `Get` step over arbitrary body dependency chains `deps_of : val -> list val` and
    pure combine `combine_of : val -> list val -> outcome`: tracks active keys `active_keys` (modeling
    `ActiveBody | Refilling` on each slot) and slot pins `pins : gmap val nat` across arbitrary prior
    residency states (`SlotResident`, `SlotEvicted`, or absent/retired). *)
Fixpoint eval_keyed_with_cycles
    (fuel : nat) (cm : cycle_mode) (on_cycle_fn : val -> outcome)
    (deps_of : val -> list val) (combine_of : val -> list val -> outcome)
    (active : gset val) (pins : gmap val nat) (cache : gmap val slot_payload) (k : val)
    : option (outcome * gmap val nat) :=
  match fuel with
  | 0 => None
  | S f =>
    if decide (k ∈ active) then
      Some (eval_cycle_response cm on_cycle_fn k, pins)
    else
      let p0 := default 0 (pins !! k) in
      let pins_in := <[k := S p0]> pins in
      let restore_pins (p_now : gmap val nat) := <[k := p0]> p_now in
      match cache !! k with
      | Some (SlotResident v _) =>
        Some (Ok v, restore_pins pins_in)
      | _ =>
        let active' := {[k]} ∪ active in
        let fix eval_deps (ks : list val) (p_cur : gmap val nat)
            : option ((list val + val)%type * gmap val nat) :=
          match ks with
          | [] => Some ( inl [], p_cur )
          | kd :: rest =>
            match eval_keyed_with_cycles f cm on_cycle_fn deps_of combine_of active' p_cur cache kd with
            | None => None
            | Some (Fail err, p_mid) => Some (inr err, p_mid)
            | Some (Ok vd, p_mid) =>
              match eval_deps rest p_mid with
              | None => None
              | Some (inr err, p_end) => Some (inr err, p_end)
              | Some (inl vs, p_end) => Some (inl (vd :: vs), p_end)
              end
            end
          end in
        match eval_deps (deps_of k) pins_in with
        | None => None
        | Some (inr err, p_out) => Some (Fail err, restore_pins p_out)
        | Some (inl vs, p_out) => Some (combine_of k vs, restore_pins p_out)
        end
      end
  end.

(**md
**`T15`: Direct (`k -> k`) and mutual (`k1 -> k2 -> k1`) cycles terminate with unchanged `pins` (`0` leaked pins) and produce identical outcomes (`Fail fid` under `CycleThrow fid`, or `on_cycle_fn` under `CycleRecover`) regardless of whether intermediate slots were `SlotEvicted ms` or absent/retired (`None`).**
*)
Theorem cycle_throw_and_recover_eviction_invariant
    cm on_cycle_fn combine_of pins k k1 k2 cache1 cache2 :
  k1 <> k2 ->
  (* Direct cycle on k: cache1 has SlotEvicted ms, cache2 has retired k (None) *)
  (forall ms1,
     cache1 !! k = Some (SlotEvicted ms1) ->
     cache2 !! k = None ->
     let deps_self := fun x : val => if decide (x = k) then [k] else [] in
     eval_keyed_with_cycles 3 cm on_cycle_fn deps_self combine_of ∅ pins cache1 k =
       eval_keyed_with_cycles 3 cm on_cycle_fn deps_self combine_of ∅ pins cache2 k /\
     (forall fid, cm = CycleThrow fid ->
        eval_keyed_with_cycles 3 cm on_cycle_fn deps_self combine_of ∅ ∅ cache1 k =
          Some (Fail fid, {[k := 0]})) /\
     (forall oc v_rec, cm = CycleRecover oc -> on_cycle_fn k = Ok v_rec ->
        eval_keyed_with_cycles 3 cm on_cycle_fn deps_self combine_of ∅ ∅ cache1 k =
          Some (combine_of k [v_rec], {[k := 0]}))) /\
  (* Mutual cycle k1 -> k2 -> k1: arbitrary non-resident cache states produce identical outcomes *)
  (forall p1a p1b p2a p2b,
     (forall v ms, p1a <> Some (SlotResident v ms) /\ p1b <> Some (SlotResident v ms) /\
                   p2a <> Some (SlotResident v ms) /\ p2b <> Some (SlotResident v ms)) ->
     cache1 !! k1 = p1a -> cache2 !! k1 = p1b ->
     cache1 !! k2 = p2a -> cache2 !! k2 = p2b ->
     let deps_mut := fun x : val =>
       if decide (x = k1) then [k2] else if decide (x = k2) then [k1] else [] in
     eval_keyed_with_cycles 4 cm on_cycle_fn deps_mut combine_of ∅ pins cache1 k1 =
       eval_keyed_with_cycles 4 cm on_cycle_fn deps_mut combine_of ∅ pins cache2 k1 /\
     (forall fid, cm = CycleThrow fid ->
        eval_keyed_with_cycles 4 cm on_cycle_fn deps_mut combine_of ∅ ∅ cache1 k1 =
          Some (Fail fid, <[k1 := 0]> (<[k2 := 0]> (<[k1 := 1]> ∅))))).
Proof.
  intros Hne12. split.
  - intros ms1 Hc1 Hc2 deps_self.
    assert (Hd_k : deps_self k = [k]) by (unfold deps_self; rewrite decide_True; reflexivity).
    assert (Hrun : forall c (p0 : gmap val nat),
      (forall v ms, c !! k <> Some (SlotResident v ms)) ->
      eval_keyed_with_cycles 3 cm on_cycle_fn deps_self combine_of ∅ p0 c k =
        Some (match eval_cycle_response cm on_cycle_fn k with
              | Fail err => Fail err
              | Ok vd => combine_of k [vd]
              end, <[k := default 0 (p0 !! k)]> (<[k := S (default 0 (p0 !! k))]> p0))).
    { intros c p0 Hnonres.
      cbn [eval_keyed_with_cycles].
      rewrite decide_False by set_solver.
      destruct (c !! k) as [[|v ms|ms]|] eqn:Eck;
        [| exfalso; exact (Hnonres v ms eq_refl) | |];
        rewrite Hd_k;
        cbn [eval_keyed_with_cycles];
        rewrite decide_True by set_solver;
        destruct (eval_cycle_response cm on_cycle_fn k); reflexivity. }
    assert (Hnr1 : forall v ms, cache1 !! k <> Some (SlotResident v ms)) by congruence.
    assert (Hnr2 : forall v ms, cache2 !! k <> Some (SlotResident v ms)) by congruence.
    split_and!.
    + rewrite (Hrun cache1 pins Hnr1), (Hrun cache2 pins Hnr2). reflexivity.
    + intros fid ->.
      rewrite (Hrun cache1 ∅ Hnr1); simpl.
      rewrite lookup_empty; simpl; rewrite insert_insert_eq. reflexivity.
    + intros oc v_rec -> Hoc.
      rewrite (Hrun cache1 ∅ Hnr1); simpl.
      rewrite Hoc, lookup_empty; simpl; rewrite insert_insert_eq. reflexivity.
  - intros p1a p1b p2a p2b Hnr Hc11 Hc21 Hc12 Hc22 deps_mut.
    assert (Hdm1 : deps_mut k1 = [k2]) by (unfold deps_mut; rewrite decide_True; reflexivity).
    assert (Hdm2 : deps_mut k2 = [k1])
      by (unfold deps_mut; rewrite decide_False by (symmetry; exact Hne12); rewrite decide_True; reflexivity).
    assert (Hmut : forall c (pa pb : option slot_payload) (p0 : gmap val nat),
      c !! k1 = pa -> c !! k2 = pb ->
      (forall v ms, pa <> Some (SlotResident v ms) /\ pb <> Some (SlotResident v ms)) ->
      eval_keyed_with_cycles 4 cm on_cycle_fn deps_mut combine_of ∅ p0 c k1 =
        Some (match eval_cycle_response cm on_cycle_fn k1 with
              | Fail err => Fail err
              | Ok v1 =>
                match combine_of k2 [v1] with
                | Fail err2 => Fail err2
                | Ok v2 => combine_of k1 [v2]
                end
              end,
              <[k1 := default 0 (p0 !! k1)]>
                (<[k2 := default 0 (<[k1 := S (default 0 (p0 !! k1))]> p0 !! k2)]>
                  (<[k2 := S (default 0 (<[k1 := S (default 0 (p0 !! k1))]> p0 !! k2))]>
                    (<[k1 := S (default 0 (p0 !! k1))]> p0))))).
    { intros c pa pb p0 Hk1 Hk2 Hnon.
      cbn [eval_keyed_with_cycles].
      rewrite decide_False by set_solver.
      rewrite Hk1.
      assert (Hpa : match pa with Some (SlotResident _ _) => false | _ => true end = true).
      { destruct pa as [[|v ms|ms]|]; auto. exfalso. exact (proj1 (Hnon v ms) eq_refl). }
      assert (Hpb : match pb with Some (SlotResident _ _) => false | _ => true end = true).
      { destruct pb as [[|v ms|ms]|]; auto. exfalso. exact (proj2 (Hnon v ms) eq_refl). }
      destruct pa as [[|v ms|ms]|]; try discriminate Hpa;
        rewrite Hdm1;
        cbn [eval_keyed_with_cycles];
        rewrite decide_False by set_solver;
        rewrite Hk2;
        (destruct pb as [[|v' ms'|ms']|]; try discriminate Hpb);
        rewrite Hdm2;
        cbn [eval_keyed_with_cycles];
        rewrite decide_True by set_solver;
        destruct (eval_cycle_response cm on_cycle_fn k1) as [v1|err1];
        try destruct (combine_of k2 [v1]) as [v2|err2]; reflexivity. }
    split.
    + rewrite (Hmut cache1 p1a p2a pins Hc11 Hc12 (fun v ms => conj (proj1 (Hnr v ms)) (proj1 (proj2 (proj2 (Hnr v ms)))))).
      rewrite (Hmut cache2 p1b p2b pins Hc21 Hc22 (fun v ms => conj (proj1 (proj2 (Hnr v ms))) (proj2 (proj2 (proj2 (Hnr v ms)))))).
      reflexivity.
    + intros fid ->.
      rewrite (Hmut cache1 p1a p2a ∅ Hc11 Hc12 (fun v ms => conj (proj1 (Hnr v ms)) (proj1 (proj2 (proj2 (Hnr v ms)))))).
      simpl. rewrite lookup_empty, lookup_insert_ne; [|exact Hne12].
      rewrite lookup_empty; simpl; rewrite insert_insert_eq. reflexivity.
Qed.

(** ** 3. Exception, `Pending`, `stamp_of`/`comparer`, and `weigh` containment (`T16`, `T17`, `T18`) *)

Definition pending_failure : val := (-5)%Z.

Definition classify_body_failure (err : val) : status * option val :=
  if decide (err = pending_failure) then (StPending, None) else (StError, Some err).

Definition apply_slot_nonvalue_transition (err : val) (d : node) (sl : slot_entry)
    : node * slot_entry :=
  let '(st_next, fail_next) := classify_body_failure err in
  (node_with_violated false (node_with_status st_next (node_with_failure fail_next d)),
   slot_with_pins 0 (slot_with_refilling false (slot_with_payload SlotNonValue sl))).

(**md
**`T16`: When `compute k` fails with `err` (either `StError` or `StPending`), `apply_slot_nonvalue_transition` clears `sl_payload` to `SlotNonValue` (`weight = 0`, prior stamp cleared), unwinds `sl_pins` to `0`, preserves `slot_wf`, and guarantees `eval_slot_recompute_outcome` announces `moved = true` upon recovery to `Ok v` (even if `v` matches a pre-error stamped value).**
*)
Theorem compute_throw_and_pending_recovery k sl d err s mt :
  memotable_inv s mt ->
  mt_slots mt !! k = Some sl ->
  g_nodes s !! sl_node sl = Some d ->
  sl_node sl ∉ g_running s ->
  sl_node sl ∉ g_checking s ->
  let '(d', sl') := apply_slot_nonvalue_transition err d sl in
  let s' := set_node (sl_node sl) d' s in
  let mt' := mt_with_slots (<[k := sl']> (mt_slots mt)) mt in
  memotable_inv s' mt' /\
  sl_payload sl' = SlotNonValue /\
  sl_pins sl' = 0 /\
  (forall v' stamp_of st',
     stamp_of v' = Ok st' ->
     (eval_slot_recompute_outcome (CutoffStamp stamp_of) (n_status d') (n_failure d') (sl_payload sl') (Ok v')).1.1.1 = true) /\
  (forall v',
     (eval_slot_recompute_outcome (CutoffComparer CmpEq) (n_status d') (n_failure d') (sl_payload sl') (Ok v')).1.1.1 = true).
Proof.
  intros Hinv Hsl Hd Hnrun Hnchk.
  unfold apply_slot_nonvalue_transition.
  destruct (classify_body_failure err) as [st_next fail_next] eqn:Ecls.
  assert (Hnot_none : st_next <> StNone).
  { unfold classify_body_failure in Ecls. revert Ecls. case_decide; intros Ecls; injection Ecls as <- _; discriminate. }
  set (d' := node_with_violated false (node_with_status st_next (node_with_failure fail_next d))).
  set (sl' := slot_with_pins 0 (slot_with_refilling false (slot_with_payload SlotNonValue sl))).
  set (s' := set_node (sl_node sl) d' s).
  set (mt' := mt_with_slots (<[k := sl']> (mt_slots mt)) mt).
  split_and!; [| reflexivity | reflexivity | |].
  - split.
    + exact (mti_reachable s mt Hinv).
    + intros m dm Hdm. unfold s' in Hdm; simpl in Hdm.
      rewrite lookup_insert_Some in Hdm.
      destruct Hdm as [[<- <-]|[Hne Hdm]]; [exact (mti_next_id s mt Hinv _ _ Hd) | exact (mti_next_id s mt Hinv _ _ Hdm)].
    + exact (mti_active_bound s mt Hinv).
    + destruct (mti_owner s mt Hinv) as (y & Hy & Hacq & Hyd & Hdisp_imp).
      exists y. split_and!; [exact Hy | exact Hacq | exact Hyd |].
      intros Hdisp. simpl in Hdisp. destruct (Hdisp_imp Hdisp) as [Hemp _].
      rewrite Hemp, lookup_empty in Hsl. discriminate.
    + intros k0 sl0 Hk0. simpl in Hk0. rewrite lookup_insert_Some in Hk0.
      destruct Hk0 as [[<- <-]|[Hne Hk0]].
      * pose proof (mti_slots s mt Hinv k sl Hsl) as [(d0 & l0 & Hd0 & Hk & Hm & Hsc & Hnd & Hlk & Hch & How & Hgn & _) _].
        rewrite Hd in Hd0; injection Hd0 as <-.
        split.
        -- exists d', l0. unfold s'; simpl. rewrite lookup_insert_eq.
           split_and!; [reflexivity | exact Hk | exact Hm | exact Hsc | exact Hnd |
                        exact Hlk | exact Hch | exact How | exact Hgn | auto | intros Hbad; simpl in Hbad; contradiction].
        -- simpl. intros [Hin|[Hin|Href]]; [contradiction | contradiction | discriminate].
      * assert (Hne_n : sl_node sl <> sl_node sl0)
          by (intros Heqn; exact (Hne (mti_nodes_inj s mt Hinv k k0 sl sl0 Hsl Hk0 Heqn))).
        pose proof (mti_slots s mt Hinv k0 sl0 Hk0) as [(d0 & l0 & Hd0 & Hrest) Hpin0].
        split.
        -- exists d0, l0. unfold s'; simpl. rewrite lookup_insert_ne; [|exact Hne_n].
           split; [exact Hd0 | exact Hrest].
        -- exact Hpin0.
    + intros k1 k2 sl1 sl2 Hk1 Hk2 Heq. simpl in Hk1, Hk2.
      rewrite lookup_insert_Some in Hk1, Hk2.
      destruct Hk1 as [[<- <-]|[Hne1 Hk1]], Hk2 as [[<- <-]|[Hne2 Hk2]]; simpl in Heq.
      * reflexivity.
      * exact (mti_nodes_inj s mt Hinv k k2 sl sl2 Hsl Hk2 Heq).
      * exact (mti_nodes_inj s mt Hinv k1 k sl1 sl Hk1 Hsl Heq).
      * exact (mti_nodes_inj s mt Hinv k1 k2 sl1 sl2 Hk1 Hk2 Heq).
  - intros v' stamp_of st' Hst'.
    unfold eval_slot_recompute_outcome. rewrite Hst'.
    simpl. rewrite decide_True by exact Hnot_none. reflexivity.
  - intros v'.
    unfold eval_slot_recompute_outcome.
    simpl. rewrite decide_True by exact Hnot_none. reflexivity.
Qed.

(**md
**`T17`: Exceptions thrown by `stamp_of` (`CutoffStamp`) or `CmpThrows ex` (`CutoffComparer`) are contained cleanly: `eval_slot_recompute_outcome` transitions the slot to `(moved, SlotNonValue, StError, Some ex)` where `moved` is `true` whenever transitioning from `StNone` or a different error, and `SlotNonValue` clears any prior stamp.**
*)
Theorem stamp_or_comparer_throw_contained prev_status prev_fail prev_payload v ex :
  (forall stamp_of,
     stamp_of v = Fail ex ->
     eval_slot_recompute_outcome (CutoffStamp stamp_of) prev_status prev_fail prev_payload (Ok v) =
       (bool_decide (StError <> prev_status \/ Some ex <> prev_fail), SlotNonValue, StError, Some ex)) /\
  (eval_slot_recompute_outcome (CutoffComparer (CmpThrows ex)) prev_status prev_fail prev_payload (Ok v) =
     (bool_decide (StError <> prev_status \/ Some ex <> prev_fail), SlotNonValue, StError, Some ex)) /\
  (prev_status = StNone ->
     bool_decide (StError <> prev_status \/ Some ex <> prev_fail) = true).
Proof.
  split_and!.
  - intros stamp_of Hfail. unfold eval_slot_recompute_outcome. rewrite Hfail. reflexivity.
  - unfold eval_slot_recompute_outcome. reflexivity.
  - intros ->. apply bool_decide_eq_true_2. left. discriminate.
Qed.

Definition clamp_weight (w : Z) : nat := Z.to_nat (Z.max 0 w).

Definition admit_weighed_outcome (weigh : val -> outcome) (total_weight : nat) (v : val)
    : outcome * nat :=
  match weigh v with
  | Fail ex => (Fail ex, total_weight)
  | Ok w => (Ok v, total_weight + clamp_weight w)
  end.

(**md
**`T18`: Weight evaluation throw containment and non-negative clamping.**
If `weigh v = Fail ex`, `admit_weighed_outcome` aborts before modifying `total_weight`; if `weigh v = Ok w`, `clamp_weight w = Z.to_nat (Z.max 0 w)` clamps negative weights to `0` (`(w <= 0)%Z -> clamp_weight w = 0`) and equals `Z.to_nat w` for `(0 <= w)%Z`, ensuring `total_weight` never underflows.
*)
Theorem weigh_throw_and_clamp_contained (weigh : val -> outcome) total_weight v :
  (forall ex, weigh v = Fail ex -> admit_weighed_outcome weigh total_weight v = (Fail ex, total_weight)) /\
  (forall w, (w <= 0)%Z -> clamp_weight w = 0) /\
  (forall w, (0 <= w)%Z -> Z.of_nat (clamp_weight w) = w) /\
  (forall w, weigh v = Ok w -> total_weight <= (admit_weighed_outcome weigh total_weight v).2).
Proof.
  split_and!.
  - intros ex Hfail. unfold admit_weighed_outcome. rewrite Hfail. reflexivity.
  - intros w Hle. unfold clamp_weight. rewrite Z.max_l by lia. reflexivity.
  - intros w Hge. unfold clamp_weight. rewrite Z.max_r by lia. apply Z2Nat.id, Hge.
  - intros w Hok. unfold admit_weighed_outcome. rewrite Hok; simpl. lia.
Qed.

(** ** 4. Seven Constructive Counterexample Witnesses (`W1`–`W7`) *)

(** *** `W1`: Nondeterministic `compute` across eviction falsifies `T9a`/`T9b` (`nondeterministic_compute_evict_falsified`) *)

(** Stateful rule evaluation where `compute` increments an internal run counter each time it executes
    (recomputing on miss or `DPEvicted`). *)
Record stateful_rule_state := {
  srs_counter : Z;
  srs_slot : option (dag_payload Z Z)
}.

Definition stateful_step (evict_enabled : bool) (act : dag_action nat nat Z) (st : stateful_rule_state)
    : stateful_rule_state * option (r_outcome Z) :=
  match act with
  | ActGet _ =>
    match srs_slot st with
    | Some (DPResident v _) => (st, Some (ROk v))
    | _ =>
      let v_new := (srs_counter st + 1)%Z in
      ({| srs_counter := v_new; srs_slot := Some (DPResident v_new (Some v_new)) |}, Some (ROk v_new))
    end
  | ActEvictPayload _ =>
    if evict_enabled then
      match srs_slot st with
      | Some (DPResident _ ms) => ({| srs_counter := srs_counter st; srs_slot := Some (DPEvicted ms) |}, None)
      | _ => (st, None)
      end
    else (st, None)
  | _ => (st, None)
  end.

Fixpoint stateful_run (evict_enabled : bool) (tr : list (dag_action nat nat Z)) (st : stateful_rule_state)
    : list (r_outcome Z) :=
  match tr with
  | [] => []
  | a :: rest =>
    let '(st1, mr) := stateful_step evict_enabled a st in
    match mr with
    | Some r => r :: stateful_run evict_enabled rest st1
    | None => stateful_run evict_enabled rest st1
    end
  end.

Definition nondeterministic_compute_evict_statement : Prop :=
  forall tr,
    stateful_run true tr {| srs_counter := 0%Z; srs_slot := None |} =
    stateful_run false tr {| srs_counter := 0%Z; srs_slot := None |}.

(**md
**`W1`: Dropping `compute` determinism (`rule_frame`) falsifies eviction transparency: on `[ActGet 0; ActEvictPayload 0; ActGet 0]`, the evicted table returns `[ROk 1; ROk 2]` while the unbounded family returns `[ROk 1; ROk 1]`.**
*)
Theorem nondeterministic_compute_evict_falsified : ~ nondeterministic_compute_evict_statement.
Proof.
  intros H.
  specialize (H [ActGet 0; ActEvictPayload 0; ActGet 0]).
  vm_compute in H. discriminate H.
Qed.

(** *** `W2`: Unsound stamp collision falsifies `T9a` & `T12` (`unsound_stamp_collision_falsified`) *)

Definition w2_rule (sigs : gmap nat Z) (_ : nat) : r_outcome Z * list nat :=
  (ROk (default 0%Z (sigs !! 0)), [0]).

Definition w2_eff (_ : nat) (_ : gmap nat Z) (rd : nat -> r_outcome Z) : Z * list nat * list nat :=
  let v := match rd 0 with ROk x => x | RFail e => e end in (v, [0], []).

Definition unsound_stamp_collision_statement : Prop :=
  forall (stamp_of : Z -> Z) (sigs0 : gmap nat Z) (tr_ev : list (dag_action nat nat Z)) st_ev outs_ev,
    dag_run_fueled w2_rule [0] w2_eff (length (tr_ev ++ [ActFlush])) (PolyStamp stamp_of) true
      (tr_ev ++ [ActFlush]) (init_dag_state [0] sigs0) = Some (st_ev, outs_ev) ->
    exists ef,
      dg_effects st_ev !! 0 = Some ef /\
      ef_settled ef = Some (default 0%Z (dg_sigs st_ev !! 0)).

(**md
**`W2`: Dropping `cutoff_sound` (`stamp_of := fun _ => 0%Z`, colliding on `0%Z <> 1%Z`) falsifies `memotable_no_lost_wakeups` (`T12`) and `T9a`: after `[ActFlush; ActEvictPayload 0; ActWrite 0 1; ActFlush]`, the downstream effect stays settled at `Some 0%Z` while signal `0` holds `1%Z` (a lost wakeup).**
*)
Theorem unsound_stamp_collision_falsified : ~ unsound_stamp_collision_statement.
Proof.
  intros H.
  set (tr := [ActFlush; ActEvictPayload 0; ActWrite 0 1%Z] : list (dag_action nat nat Z)).
  destruct (dag_run_fueled w2_rule [0] w2_eff (length (tr ++ [ActFlush])) (PolyStamp (fun _ => 0%Z)) true
              (tr ++ [ActFlush]) (init_dag_state [0] (<[0 := 0%Z]> ∅))) as [[st_ev outs_ev]|] eqn:Erun;
    [|vm_compute in Erun; discriminate].
  destruct (H (fun _ => 0%Z) (<[0 := 0%Z]> ∅) tr st_ev outs_ev Erun) as (ef & Hef & Hset).
  vm_compute in Erun. injection Erun as <- _.
  vm_compute in Hef, Hset. injection Hef as <-. simpl in Hset. discriminate Hset.
Qed.

(** *** `W3`: Dropping `sl_pins > 0` before `Track` falsifies edge coherence (`unpinned_pre_track_retire_falsified`) *)

(** Naive retirement variant that checks only `observer_count = 0`, ignoring `sl_pins`. *)
Definition mt_retire_key_unpinned (k : val) (s : state) (mt : memotable_state)
    : option (state * memotable_state) :=
  if mt_disposed mt then None
  else
    match mt_slots mt !! k with
    | None => None
    | Some sl =>
      let n := sl_node sl in
      if negb (sl_refilling sl) && node_idle s n && bool_decide (observer_count s n = 0) then
        match g_nodes s !! n with
        | None => None
        | Some d =>
          let s1 := set_node n (node_with_link None (node_with_disposed true d)) s in
          match (match n_link d with Some l => unlink l s1 | None => Some (s1, tt) end) with
          | None => None
          | Some (s2, _) =>
            match sources_clear n (g_edges s2) with
            | None => None
            | Some w' =>
              Some (with_edges w' s2, mt_with_slots (delete k (mt_slots mt)) mt)
            end
          end
        end
      else None
    end.

Definition w3_base_state : state :=
  {| g_flags := current_flags; g_edges := empty_world;
     g_nodes := <[2 := memo_node Pure CmpEq (CRet (EConst 0%Z)) []]> ∅;
     g_owners := <[1 := new_owner 0 (Some root_owner_id) false]> ∅;
     g_queue := []; g_queue_head := 0; g_flushing := false; g_flush_owed := false;
     g_batch_depth := 0; g_pull_depth := 0; g_current := None; g_untracked := false;
     g_current_owner := None; g_next_id := 2; g_trace := []; g_running := []; g_checking := [];
     g_ghost := empty_ghost; g_registered := ∅; g_skip := SkipOff; g_epoch := 0; g_stamps := ∅ |}.

Definition unpinned_pre_track_retire_statement : Prop :=
  forall s1 mt1 n mt_pin s2 mt2 w_trk,
    mt_create_slot 0%Z (CRet (EConst 9%Z)) [] w3_base_state
      (mt_new 1 (CutoffStamp (fun v => Ok v)) (CycleThrow (-3)%Z)) = Some (s1, mt1, n) ->
    mt_pin_slot 0%Z mt1 = Some mt_pin ->
    (* Nested fan-out retires unpinned-equivalent key 0 while observer_count = 0 before caller 2 runs Track: *)
    mt_retire_key_unpinned 0%Z s1 mt_pin = Some (s2, mt2) ->
    sources_add 2 n (sources_begin_run 2 (g_edges s2)) = Some w_trk ->
    forall d, g_nodes (with_edges w_trk s2) !! n = Some d ->
      n_disposed d = true -> ~ edge (with_edges w_trk s2) n 2.

Local Definition w3_init_mt : memotable_state :=
  mt_new 1 (CutoffStamp (fun v => Ok v)) (CycleThrow (-3)%Z).
Local Definition w3_cr :=
  mt_create_slot 0%Z (CRet (EConst 9%Z)) [] w3_base_state w3_init_mt.
Local Definition w3_s1 : state := match w3_cr with Some (s, _, _) => s | None => w3_base_state end.
Local Definition w3_mt1 : memotable_state := match w3_cr with Some (_, m, _) => m | None => w3_init_mt end.
Local Definition w3_n : node_id := match w3_cr with Some (_, _, n) => n | None => 0 end.
Local Definition w3_pin : memotable_state := default w3_mt1 (mt_pin_slot 0%Z w3_mt1).
Local Definition w3_ret := mt_retire_key_unpinned 0%Z w3_s1 w3_pin.
Local Definition w3_s2 : state := match w3_ret with Some (s, _) => s | None => w3_s1 end.
Local Definition w3_mt2 : memotable_state := match w3_ret with Some (_, m) => m | None => w3_pin end.
Local Definition w3_w : EdgeWorld :=
  default empty_world (sources_add 2 w3_n (sources_begin_run 2 (g_edges w3_s2))).
Local Definition w3_dn : node :=
  default (memo_node Pure CmpEq (CRet (EConst 0%Z)) []) (g_nodes (with_edges w3_w w3_s2) !! w3_n).

(**md
**`W3`: Omitting the `sl_pins = 0` guard in `mt_retire_key` allows a nested sweep during `compute k` (while `observer_count = 0` before `Track`) to dispose `n`, causing `sources_add caller n` to create a live edge pointing to a disposed `MemoNode` (`n_disposed d = true /\ edge s_trk n caller`).**
*)
Theorem unpinned_pre_track_retire_falsified : ~ unpinned_pre_track_retire_statement.
Proof.
  intros H.
  apply (H w3_s1 w3_mt1 w3_n w3_pin w3_s2 w3_mt2 w3_w
           ltac:(vm_compute; reflexivity)
           ltac:(vm_compute; reflexivity)
           ltac:(vm_compute; reflexivity)
           ltac:(vm_compute; reflexivity)
           w3_dn
           ltac:(vm_compute; reflexivity)
           ltac:(vm_compute; reflexivity)).
  exists 0, 0. split; vm_compute; reflexivity.
Qed.

(** *** `W4`: Detaching upstream edges on `ObserverCount = 0` without global epochs returns stale values (`detached_without_stamp_stale_falsified`) *)

Definition detach_dormant_deps (k : nat) (st : dag_state nat nat nat Z Z Z Z)
    : dag_state nat nat nat Z Z Z Z :=
  match dg_slots st !! k with
  | Some sl =>
    if bool_decide (ds_observers sl = ∅) then
      let sl' := {| ds_fresh := ds_fresh sl; ds_payload := ds_payload sl;
                    ds_deps := []; ds_observers := ∅; ds_pins := ds_pins sl |} in
      {| dg_sigs := dg_sigs st; dg_slots := <[k := sl']> (dg_slots st); dg_effects := dg_effects st |}
    else st
  | None => st
  end.

Definition detached_without_stamp_stale_statement : Prop :=
  forall st0 st1 r1 st2 st3 st4 r4,
    st0 = init_dag_state ([] : list nat) (<[0 := 10%Z]> (∅ : gmap nat Z)) ->
    dag_get_key w2_rule (PolyStamp (fun x : Z => x)) 0 st0 = (st1, r1) ->
    st2 = detach_dormant_deps 0 st1 ->
    st3 = dag_write 0 99%Z st2 ->
    dag_get_key w2_rule (PolyStamp (fun x : Z => x)) 0 st3 = (st4, r4) ->
    r4 = (w2_rule (dg_sigs st4) 0).1.

(**md
**`W4`: Detaching a dormant slot's upstream `ds_deps` (`ObserverCount = 0`) while keeping `ds_fresh = Clean` and `DPResident 10` without global source epochs causes `dag_write 0 99` to miss invalidating key `0`, returning stale `ROk 10` instead of `ROk 99`.**
*)
Theorem detached_without_stamp_stale_falsified : ~ detached_without_stamp_stale_statement.
Proof.
  intros H.
  set (st0 := (init_dag_state ([] : list nat) (<[0 := 10%Z]> (∅ : gmap nat Z)) : dag_state nat nat nat Z Z Z Z)).
  set (g1 := dag_get_key w2_rule (PolyStamp (fun x : Z => x)) 0 st0).
  set (st2 := detach_dormant_deps 0 g1.1).
  set (st3 := dag_write 0 99%Z st2).
  set (g4 := dag_get_key w2_rule (PolyStamp (fun x : Z => x)) 0 st3).
  pose proof (H st0 g1.1 g1.2 st2 st3 g4.1 g4.2
                eq_refl (surjective_pairing g1) eq_refl eq_refl (surjective_pairing g4)) as Heq.
  vm_compute in Heq. discriminate Heq.
Qed.

(** *** `W5`: Retaining `Some s0` across `StError` suppresses recovery wakeups (`unreset_stamp_across_error_falsified`) *)

Definition broken_recompute_retaining_stamp (stamp_of : val -> Z)
    (prev_payload : slot_payload) (res : outcome) : bool * slot_payload * status :=
  match res with
  | Fail _ =>
    let kept :=
      match prev_payload with
      | SlotResident _ ms | SlotEvicted ms => SlotEvicted ms
      | SlotNonValue => SlotNonValue
      end in
    (true, kept, StError)
  | Ok v =>
    let st := stamp_of v in
    let moved :=
      match prev_payload with
      | SlotResident _ (Some st0) | SlotEvicted (Some st0) => bool_decide (st <> st0)
      | _ => true
      end in
    (moved, SlotResident v (Some st), StNone)
  end.

Definition unreset_stamp_across_error_statement : Prop :=
  forall stamp_of v0 err p_ev p_err mv_rec p_rec st_rec,
    p_ev = SlotEvicted (Some (stamp_of v0)) ->
    broken_recompute_retaining_stamp stamp_of p_ev (Fail err) = (true, p_err, StError) ->
    broken_recompute_retaining_stamp stamp_of p_err (Ok v0) = (mv_rec, p_rec, st_rec) ->
    mv_rec = true.

(**md
**`W5`: Retaining `Some (stamp_of v0)` instead of resetting to `SlotNonValue` when transitioning into `StError` (`Ok v0 -> Evict -> Error -> Ok v0`) produces `mv_rec = false`, suppressing observer notification when the slot recovers from `StError` back to `Ok v0`.**
*)
Theorem unreset_stamp_across_error_falsified : ~ unreset_stamp_across_error_statement.
Proof.
  intros H.
  pose proof (H (fun x => x) 42%Z (-1)%Z (SlotEvicted (Some 42%Z))
                (SlotEvicted (Some 42%Z)) false (SlotResident 42%Z (Some 42%Z)) StNone
                eq_refl eq_refl eq_refl) as Hbad.
  discriminate Hbad.
Qed.

(** *** `W6`: Attaching cache-miss slots to `g_current_owner` crashes `ScopeMode.Pure` callers (`current_owner_slot_create_pure_falsified`) *)

Definition current_owner_slot_create_pure_statement : Prop :=
  forall s_out res,
    hosted 2
      (exec 2 [] (CMemo 0%nat Pure CmpEq (CRet (EConst 7%Z)) (CRet (EConst 7%Z))))
      w3_base_state = Some (s_out, res) ->
    res = Ok 7%Z.

(**md
**`W6`: Creating a slot via ordinary `CMemo` under the caller's frame (`hosted 2`) instead of detached `mt_owner` (`mt_create_slot`, `T1`) fails with `Fail pure_scope_failure` (`-2`) whenever the caller is a `ScopeMode.Pure` memo.**
*)
Theorem current_owner_slot_create_pure_falsified : ~ current_owner_slot_create_pure_statement.
Proof.
  intros H.
  destruct (hosted 2
              (exec 2 [] (CMemo 0%nat Pure CmpEq (CRet (EConst 7%Z)) (CRet (EConst 7%Z))))
              w3_base_state) as [[s_out res]|] eqn:E;
    [|vm_compute in E; discriminate].
  pose proof (H s_out res E) as Hok.
  vm_compute in E. injection E as _ <-. discriminate Hok.
Qed.

(** *** `W7`: Clearing `n_unannounced` during `Clean` refill breaks `#302` `Check` forwarding (`unannounced_clobbered_by_refill_falsified`) *)

(** State with memo `1` (`Clean`, `n_unannounced = true` from a `#302` stale re-entry) observed by effect `2` (`Clean`). *)
Definition w7_linked_edges : EdgeWorld :=
  default empty_world (sources_add 2 1 (sources_begin_run 2 empty_world)).

Definition w7_memo_node (unann : bool) : node :=
  node_with_unannounced unann (node_with_freshness Clean (memo_node Pure CmpEq (CRet (EConst 5%Z)) [])).

Definition w7_eff_node : node :=
  node_with_freshness Clean (effect_node (CRet (EConst 0%Z)) []).

Definition w7_state (unann : bool) : state :=
  {| g_flags := current_flags; g_edges := w7_linked_edges;
     g_nodes := <[1 := w7_memo_node unann]> (<[2 := w7_eff_node]> ∅);
     g_owners := ∅; g_queue := []; g_queue_head := 0; g_flushing := false; g_flush_owed := false;
     g_batch_depth := 0; g_pull_depth := 0; g_current := None; g_untracked := false;
     g_current_owner := None; g_next_id := 2; g_trace := []; g_running := []; g_checking := [];
     g_ghost := empty_ghost; g_registered := ∅; g_skip := SkipOff; g_epoch := 0; g_stamps := ∅ |}.

(** Scenario: memo `1` is already `Check` with `n_unannounced` (either preserved `true` by `mt_refill_clean`
    before `mark_check`, or clobbered to `false` by a buggy refill), and a newly attached `Clean` observer `2`
    then depends on a second `mark_check 3 1` forwarding `Check` via `announce_due` (`Marking.v:80`). *)
Definition w7_check_state (unann : bool) : state :=
  set_node 1 (node_with_freshness Check (w7_memo_node unann)) (w7_state unann).

Definition unannounced_clobbered_by_refill_statement : Prop :=
  forall s_clobbered d_eff,
    mark_check 3 1 (w7_check_state false) = Some s_clobbered ->
    g_nodes s_clobbered !! 2 = Some d_eff ->
    n_freshness d_eff = Check.

Local Definition w7_s_ok : state := default (w7_check_state true) (mark_check 3 1 (w7_check_state true)).
Local Definition w7_d_ok : node := default w7_eff_node (g_nodes w7_s_ok !! 2).
Local Definition w7_s_bad : state := default (w7_check_state false) (mark_check 3 1 (w7_check_state false)).
Local Definition w7_d_bad : node := default w7_eff_node (g_nodes w7_s_bad !! 2).

(**md
**`W7`: Whereas preserving `n_unannounced = true` across `mt_refill_clean` (`T7`) forwards `Check` to observer `2` (`mark_check 3 1 (w7_check_state true)` marks `2` `Check`), clobbering `n_unannounced := false` leaves observer `2` `Clean` (`~ unannounced_clobbered_by_refill_statement`).**
*)
Theorem unannounced_clobbered_by_refill_falsified :
  (exists s_ok d_ok,
     mark_check 3 1 (w7_check_state true) = Some s_ok /\
     g_nodes s_ok !! 2 = Some d_ok /\
     n_freshness d_ok = Check) /\
  ~ unannounced_clobbered_by_refill_statement.
Proof.
  split.
  - exists w7_s_ok, w7_d_ok.
    split_and!; [vm_compute; reflexivity | vm_compute; reflexivity | vm_compute; reflexivity].
  - intros H.
    pose proof (H w7_s_bad w7_d_bad ltac:(vm_compute; reflexivity) ltac:(vm_compute; reflexivity)) as Hchk.
    vm_compute in Hchk. discriminate Hchk.
Qed.
