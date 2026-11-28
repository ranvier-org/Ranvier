From stdpp Require Import prelude gmap.
From Stdlib Require Import ZArith Sorted.
From Ranvier.Base Require Import Prelude Syntax.
From Ranvier.Pure Require Import ObserverSet SourceList State Edges Marking Engine Check Runs Scheduler Ownership Collections.

Open Scope nat_scope.

(**md # Keyed demand memoization with decoupled payload eviction (`Pure/MemoTable.v`)

This module defines the minimal proved semantic kernel for `MemoTable<'K, 'V, 'Stamp>` and proves
Layers 1 and 2 (`T1`–`T12`, including `T9a` and `T9b`):

1. **Graph integration, ownership, and edge coherence (`T1`–`T6`)** directly over `State.state`,
   `EdgeWorld`, and `owner_state`:
   - `T1` (`memotable_create_slot_pure_caller_ok`)
   - `T2` (`memotable_body_pure_enforced`)
   - `T3` (`memotable_slot_sharing_and_dedup`)
   - `T4` (`memotable_retire_key_preserves_coherent`)
   - `T5` (`memotable_dispose_passive_teardown`)
   - `T6` (`memotable_inv_preserved`)
2. **Payload eviction, hosted `Clean` refill, and cutoff simulation (`T7`–`T12`)**:
   - `T7` (`refill_clean_preserves_graph_and_unannounced`)
   - `T8` (`recompute_evicted_cutoff_sound`)
   - `T9a` (`memotable_exact_refines_family`)
   - `T9b` (`memotable_settled_refines_family`)
   - `T10` (`unbounded_family_refines_memotable`)
   - `T11` (`resolve_check_evicted_cutoff_no_refill`)
   - `T12` (`memotable_no_lost_wakeups`) *)

(** ** Failure constants *)

Definition cycle_detected_failure : val := (-3)%Z.
Definition disposed_table_failure : val := (-4)%Z.

(** ** Minimal kernel types *)

Inductive cutoff_mode :=
  | CutoffStamp (stamp_of : val -> outcome)
  | CutoffComparer (cmp : comparer).

Inductive cycle_mode :=
  | CycleThrow (fid : val)
  | CycleRecover (on_cycle : val -> outcome).

Inductive slot_payload :=
  | SlotNonValue
  | SlotResident (v : val) (ms : option val)
  | SlotEvicted (ms : option val).

Global Instance slot_payload_eq_dec : EqDecision slot_payload.
Proof. solve_decision. Defined.

Record slot_entry := {
  sl_node : node_id;
  sl_payload : slot_payload;
  sl_pins : nat;
  sl_refilling : bool
}.

Record memotable_state := {
  mt_owner : owner_id;
  mt_disposed : bool;
  mt_cutoff : cutoff_mode;
  mt_cycle : cycle_mode;
  mt_slots : gmap val slot_entry
}.

Definition slot_with_payload (p : slot_payload) (sl : slot_entry) : slot_entry :=
  {| sl_node := sl_node sl; sl_payload := p; sl_pins := sl_pins sl; sl_refilling := sl_refilling sl |}.

Definition slot_with_pins (pins : nat) (sl : slot_entry) : slot_entry :=
  {| sl_node := sl_node sl; sl_payload := sl_payload sl; sl_pins := pins; sl_refilling := sl_refilling sl |}.

Definition slot_with_refilling (r : bool) (sl : slot_entry) : slot_entry :=
  {| sl_node := sl_node sl; sl_payload := sl_payload sl; sl_pins := sl_pins sl; sl_refilling := r |}.

Definition mt_with_slots (slots : gmap val slot_entry) (mt : memotable_state) : memotable_state :=
  {| mt_owner := mt_owner mt; mt_disposed := mt_disposed mt; mt_cutoff := mt_cutoff mt;
     mt_cycle := mt_cycle mt; mt_slots := slots |}.

Definition mt_with_disposed (d : bool) (mt : memotable_state) : memotable_state :=
  {| mt_owner := mt_owner mt; mt_disposed := d; mt_cutoff := mt_cutoff mt;
     mt_cycle := mt_cycle mt; mt_slots := mt_slots mt |}.

Definition observer_count (s : state) (n : node_id) : nat :=
  length (observer_items (observers_of (g_edges s) n)).

Definition node_idle (s : state) (n : node_id) : bool :=
  negb (bool_decide (n ∈ g_running s)) && negb (bool_decide (n ∈ g_checking s)).

(** ** Layer 1: Graph integration, ownership, and edge coherence (`State.state`) *)

Definition payload_matches_cutoff (p : slot_payload) (cm : cutoff_mode) (d : node) : Prop :=
  match p, cm with
  | SlotResident v (Some st), CutoffStamp f => n_value d = v /\ f v = Ok st
  | SlotResident v None, CutoffComparer _ => n_value d = v
  | SlotEvicted (Some _), CutoffStamp _ => True
  | SlotEvicted None, CutoffComparer _ => True
  | _, _ => False
  end.

Definition slot_wf (s : state) (mt : memotable_state) (sl : slot_entry) : Prop :=
  (exists d l,
    g_nodes s !! sl_node sl = Some d /\
    n_kind d = KMemo /\
    n_mode d = Pure /\
    n_scope d = None /\
    n_disposed d = false /\
    n_link d = Some l /\
    l_child l = sl_node sl /\
    l_owner l = mt_owner mt /\
    (forall y, g_owners s !! mt_owner mt = Some y ->
       l_generation l = Some (o_generation y) /\ l ∈ o_children y) /\
    (n_status d <> StNone -> sl_payload sl = SlotNonValue) /\
    (n_status d = StNone -> payload_matches_cutoff (sl_payload sl) (mt_cutoff mt) d)) /\
  ((sl_node sl ∈ g_running s \/ sl_node sl ∈ g_checking s \/ sl_refilling sl = true) ->
   0 < sl_pins sl).

Record memotable_inv (s : state) (mt : memotable_state) : Prop := {
  mti_reachable : world_reachable (g_edges s);
  mti_next_id : forall n d, g_nodes s !! n = Some d -> n <= g_next_id s;
  mti_active_bound : forall n, (n ∈ g_running s \/ n ∈ g_checking s) -> n <= g_next_id s;
  mti_owner : exists y,
    g_owners s !! mt_owner mt = Some y /\
    acq_ok y /\
    o_disposed y = mt_disposed mt /\
    (mt_disposed mt = true -> mt_slots mt = ∅ /\ o_children y = []);
  mti_slots : forall k sl, mt_slots mt !! k = Some sl -> slot_wf s mt sl;
  mti_nodes_inj : forall k1 k2 sl1 sl2,
    mt_slots mt !! k1 = Some sl1 ->
    mt_slots mt !! k2 = Some sl2 ->
    sl_node sl1 = sl_node sl2 ->
    k1 = k2
}.

Definition mt_new (o : owner_id) (cutoff : cutoff_mode) (cycle : cycle_mode) : memotable_state :=
  {| mt_owner := o; mt_disposed := false; mt_cutoff := cutoff; mt_cycle := cycle; mt_slots := ∅ |}.

Lemma memotable_inv_new s o cutoff cycle :
  world_reachable (g_edges s) ->
  (forall n d, g_nodes s !! n = Some d -> n <= g_next_id s) ->
  (forall n, (n ∈ g_running s \/ n ∈ g_checking s) -> n <= g_next_id s) ->
  g_owners s !! o = Some (new_owner 0 (Some root_owner_id) false) ->
  memotable_inv s (mt_new o cutoff cycle).
Proof.
  intros Hr Hnid Hact Ho. split; [exact Hr|exact Hnid|exact Hact| | |].
  - eexists. split_and!; [exact Ho| |reflexivity|intros Hfalse; discriminate].
    split; simpl; try apply SSorted_nil; try apply Forall_nil_2; reflexivity.
  - intros k sl Hk. simpl in Hk. rewrite lookup_empty in Hk. discriminate.
  - intros k1 k2 sl1 sl2 Hk1. simpl in Hk1. rewrite lookup_empty in Hk1. discriminate.
Qed.

Lemma acq_ok_owner_with_child l y :
  l_acquired l = o_acquisitions y ->
  acq_ok y ->
  acq_ok (owner_with_child l y).
Proof.
  intros Hla [Hc Ho Hclt Holt Hdisj Henv Hlen].
  split; simpl.
  - apply ss_snoc; [exact Hc|].
    apply Forall_forall. intros m Hm.
    eapply Forall_forall in Hclt; [|exact Hm]. unfold link_before. lia.
  - exact Ho.
  - apply Forall_app_2.
    + apply Forall_forall. intros m Hm.
      eapply Forall_forall in Hclt; [|exact Hm]. lia.
    + apply Forall_singleton. lia.
  - apply Forall_forall. intros a Ha.
    eapply Forall_forall in Holt; [|exact Ha]. lia.
  - apply Forall_app_2; [exact Hdisj|].
    apply Forall_singleton. intros Hin.
    eapply Forall_forall in Holt; [|exact Hin]. lia.
  - exact Henv.
  - exact Hlen.
Qed.

Definition mt_create_slot (k : val) (body : cmd) (e : env)
    (s : state) (mt : memotable_state) : option (state * memotable_state * node_id) :=
  if mt_disposed mt then None
  else
    match mt_slots mt !! k with
    | Some sl => Some (s, mt, sl_node sl)
    | None =>
      match g_owners s !! mt_owner mt with
      | None => None
      | Some y =>
        if o_disposed y then None
        else
          let n := S (g_next_id s) in
          let l := {| l_child := n; l_owner := mt_owner mt;
                      l_generation := Some (o_generation y); l_acquired := o_acquisitions y |} in
          let d := node_with_link (Some l) (memo_node Pure CmpEq body e) in
          let s1 := ghost_publish n (set_node n d (with_next_id n s)) in
          let s2 := with_owners (<[mt_owner mt := owner_with_child l y]> (g_owners s1)) s1 in
          let sl := {| sl_node := n; sl_payload := SlotNonValue; sl_pins := 0; sl_refilling := false |} in
          let mt' := mt_with_slots (<[k := sl]> (mt_slots mt)) mt in
          Some (s2, mt', n)
      end
    end.

(**md
**`T1`: Calling `mt_create_slot` on an absent/retired key from inside a `ScopeMode.Pure` memo or `untrack` block attaches the new `KMemo` node to `mt_owner` without setting `n_violated` on the caller or polluting `g_edges`.**
*)
Theorem memotable_create_slot_pure_caller_ok k body e s mt :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  exists s' mt' n,
    mt_create_slot k body e s mt = Some (s', mt', n) /\
    memotable_inv s' mt' /\
    g_edges s' = g_edges s /\
    g_current s' = g_current s /\
    g_current_owner s' = g_current_owner s /\
    g_untracked s' = g_untracked s /\
    (forall caller dc,
       g_nodes s !! caller = Some dc ->
       exists dc', g_nodes s' !! caller = Some dc' /\
                   n_violated dc' = n_violated dc /\
                   sources_of (g_edges s') caller = sources_of (g_edges s) caller).
Proof.
  intros Hinv Hlive.
  destruct (mti_owner s mt Hinv) as (y & Hy & Hacq & Hydisp & _).
  rewrite Hlive in Hydisp.
  unfold mt_create_slot. rewrite Hlive.
  destruct (mt_slots mt !! k) as [sl|] eqn:Eslot.
  - exists s, mt, (sl_node sl). split_and!; try done.
    intros caller dc Hdc. exists dc. split_and!; done.
  - rewrite Hy, Hydisp.
    eexists _, _, _. split; [reflexivity|].
    set (n := S (g_next_id s)).
    set (l := {| l_child := n; l_owner := mt_owner mt;
                 l_generation := Some (o_generation y); l_acquired := o_acquisitions y |}).
    set (d := node_with_link (Some l) (memo_node Pure CmpEq body e)).
    set (s1 := ghost_publish n (set_node n d (with_next_id n s))).
    set (s2 := with_owners (<[mt_owner mt := owner_with_child l y]> (g_owners s1)) s1).
    assert (Hs1_eq : g_nodes s1 = <[n := d]> (g_nodes s) /\
                     g_edges s1 = g_edges s /\
                     g_owners s1 = g_owners s /\
                     g_next_id s1 = n /\
                     g_running s1 = g_running s /\
                     g_checking s1 = g_checking s /\
                     g_current s1 = g_current s /\
                     g_current_owner s1 = g_current_owner s /\
                     g_untracked s1 = g_untracked s).
    { unfold s1, ghost_publish. case_match; split_and!; reflexivity. }
    destruct Hs1_eq as (Hn1 & He1 & Ho1 & Hnx1 & Hr1 & Hc1 & Hcur1 & Hco1 & Hun1).
    assert (Hg_nodes_s2 : g_nodes s2 = <[n := d]> (g_nodes s)) by exact Hn1.
    assert (Hg_edges_s2 : g_edges s2 = g_edges s) by exact He1.
    assert (Hg_owners_s2 : g_owners s2 = <[mt_owner mt := owner_with_child l y]> (g_owners s))
      by (unfold s2; simpl; rewrite Ho1; reflexivity).
    split_and!; [| exact Hg_edges_s2 | exact Hcur1 | exact Hco1 | exact Hun1 |].
    + split.
      * rewrite Hg_edges_s2. exact (mti_reachable s mt Hinv).
      * intros m dm Hdm. rewrite Hg_nodes_s2, lookup_insert_Some in Hdm.
        destruct Hdm as [[<- <-]|[Hne Hdm]].
        -- unfold s2; simpl; rewrite Hnx1. lia.
        -- pose proof (mti_next_id s mt Hinv m dm Hdm). unfold s2; simpl; rewrite Hnx1; subst n; lia.
      * intros m Hm. unfold s2 in Hm; simpl in Hm; rewrite Hr1, Hc1 in Hm.
        pose proof (mti_active_bound s mt Hinv m Hm). unfold s2; simpl; rewrite Hnx1; subst n; lia.
      * exists (owner_with_child l y). rewrite Hg_owners_s2, lookup_insert_eq.
        split_and!; [reflexivity| | simpl; congruence | intros Hfalse; simpl in Hfalse; congruence].
        apply acq_ok_owner_with_child; [reflexivity|exact Hacq].
      * intros k' sl' Hk'. simpl in Hk'. rewrite lookup_insert_Some in Hk'.
        destruct Hk' as [[<- <-]|[Hne Hk']].
        -- split.
           ++ exists d, l. rewrite Hg_nodes_s2, lookup_insert_eq.
              split_and!; try reflexivity.
              ** intros y' Hy'. rewrite Hg_owners_s2, lookup_insert_eq in Hy'.
                 injection Hy' as <-. simpl. split; [reflexivity|].
                 apply elem_of_app. right. by left.
              ** intros Hst. discriminate.
           ++ unfold s2; simpl; rewrite Hr1, Hc1. intros [Hin|[Hin|Href]]; [| |discriminate].
              ** exfalso. pose proof (mti_active_bound s mt Hinv n (or_introl Hin)). subst n. lia.
              ** exfalso. pose proof (mti_active_bound s mt Hinv n (or_intror Hin)). subst n. lia.
        -- pose proof (mti_slots s mt Hinv k' sl' Hk') as [Hswf Hpin].
           destruct Hswf as (d0 & l0 & Hd0 & Hkind & Hmode & Hsc & Hndisp & Hlink & Hchild & Hlown & Hgen & Hnon & Hrd).
           assert (Hlt : sl_node sl' < n).
           { pose proof (mti_next_id s mt Hinv _ _ Hd0). subst n. lia. }
           split.
           ++ exists d0, l0. rewrite Hg_nodes_s2, lookup_insert_ne; [|lia].
              split_and!; try assumption.
              intros y' Hy'. rewrite Hg_owners_s2, lookup_insert_eq in Hy'.
              injection Hy' as <-. destruct (Hgen y Hy) as [Hg1 Hg2].
              simpl. split; [exact Hg1|]. apply elem_of_app. by left.
           ++ unfold s2; simpl; rewrite Hr1, Hc1. intros Hact. apply Hpin. exact Hact.
      * intros k1 k2 sl1 sl2 Hk1 Hk2 Heq. simpl in Hk1, Hk2.
        rewrite lookup_insert_Some in Hk1, Hk2.
        destruct Hk1 as [[<- <-]|[Hne1 Hk1]], Hk2 as [[<- <-]|[Hne2 Hk2]].
        -- reflexivity.
        -- pose proof (mti_slots s mt Hinv k2 sl2 Hk2) as [(d2 & _ & Hd2 & _) _].
           pose proof (mti_next_id s mt Hinv _ _ Hd2). simpl in Heq. subst n. lia.
        -- pose proof (mti_slots s mt Hinv k1 sl1 Hk1) as [(d1 & _ & Hd1 & _) _].
           pose proof (mti_next_id s mt Hinv _ _ Hd1). simpl in Heq. subst n. lia.
        -- exact (mti_nodes_inj s mt Hinv k1 k2 sl1 sl2 Hk1 Hk2 Heq).
    + intros caller dc Hdc.
      assert (Hne : n <> caller).
      { pose proof (mti_next_id s mt Hinv caller dc Hdc). subst n. lia. }
      exists dc. rewrite Hg_nodes_s2, lookup_insert_ne; [|exact Hne].
      rewrite Hg_edges_s2. split_and!; [exact Hdc | reflexivity | reflexivity].
Qed.

Inductive impure_creation_cmd : cmd -> Prop :=
  | ImpureMemo x m q b k : impure_creation_cmd (CMemo x m q b k)
  | ImpureEffect x b k : impure_creation_cmd (CEffect x b k)
  | ImpureCleanup b k : impure_creation_cmd (CCleanup b k).

Lemma ghost_publish_fields n s :
  g_nodes (ghost_publish n s) = g_nodes s /\
  g_owners (ghost_publish n s) = g_owners s /\
  g_edges (ghost_publish n s) = g_edges s /\
  g_current (ghost_publish n s) = g_current s /\
  g_current_owner (ghost_publish n s) = g_current_owner s.
Proof. unfold ghost_publish. case_match; split_and!; reflexivity. Qed.

Lemma current_owner_pure_memo h d s :
  g_current_owner s = None ->
  g_current s = Some h ->
  g_nodes s !! h = Some d ->
  n_scope d = None ->
  n_kind d = KMemo ->
  n_mode d = Pure ->
  current_owner s = Some (set_node h (node_with_violated true d) s, None).
Proof.
  intros Hco Hcur Hd Hsc Hk Hm.
  unfold current_owner. rewrite Hco, Hcur, Hd, Hsc, Hk, Hm. reflexivity.
Qed.

(**md
**`T2`: Every `MemoTable` slot body executes with `ScopeMode.Pure` (`n_kind = KMemo`, `n_mode = Pure`, `n_scope = None`); attempting to create a `CMemo`, `CEffect`, or `CCleanup` inside `hosted (sl_node sl)` fails with `pure_scope_failure` and leaves all owners (`g_owners`) untouched.**
*)
Theorem memotable_body_pure_enforced f k sl e c s mt :
  memotable_inv s mt ->
  mt_slots mt !! k = Some sl ->
  impure_creation_cmd c ->
  exists s',
    hosted (sl_node sl) (exec (S f) e c) s = Some (s', Fail pure_scope_failure) /\
    g_owners s' = g_owners s /\
    g_edges s' = g_edges s /\
    (exists d', g_nodes s' !! sl_node sl = Some d' /\ n_violated d' = true).
Proof.
  intros Hinv Hslot Himp.
  pose proof (mti_slots s mt Hinv k sl Hslot) as [(d & l & Hd & Hkind & Hmode & Hscope & _) _].
  assert (Hne : S (g_next_id s) <> sl_node sl).
  { pose proof (mti_next_id s mt Hinv _ _ Hd). lia. }
  destruct Himp as [x m q b k0 | x b k0 | b k0].
  - unfold hosted, m_bind, m_modify, m_return. cbn [exec].
    unfold next_id, add_node, m_bind, m_modify, m_return.
    set (s_in := ghost_publish (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))
                   (set_node (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))
                     (memo_node m q b ((x, Z.of_nat (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))) :: e))
                     (with_next_id (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))
                       (with_current_owner None (with_current (Some (sl_node sl)) s))))).
    destruct (ghost_publish_fields (S (g_next_id s))
                (set_node (S (g_next_id s)) (memo_node m q b ((x, Z.of_nat (S (g_next_id s))) :: e))
                  (with_next_id (S (g_next_id s)) (with_current_owner None (with_current (Some (sl_node sl)) s)))))
      as (Hgn & Hgo & Hge & Hgc & Hgco).
    assert (Hco_eq : current_owner s_in = Some (set_node (sl_node sl) (node_with_violated true d) s_in, None)).
    { apply current_owner_pure_memo; [exact Hgco | exact Hgc | | exact Hscope | exact Hkind | exact Hmode].
      change (g_nodes s_in) with (g_nodes (ghost_publish (S (g_next_id s))
        (set_node (S (g_next_id s)) (memo_node m q b ((x, Z.of_nat (S (g_next_id s))) :: e))
          (with_next_id (S (g_next_id s)) (with_current_owner None (with_current (Some (sl_node sl)) s)))))).
      rewrite Hgn; simpl. rewrite lookup_insert_ne; [exact Hd | exact Hne]. }
    rewrite Hco_eq; simpl.
    eexists. split_and!; [reflexivity | exact Hgo | exact Hge |].
    eexists. simpl. rewrite lookup_insert_eq. split; reflexivity.
  - unfold hosted, m_bind, m_modify, m_return. cbn [exec].
    unfold next_id, add_node, m_bind, m_modify, m_return.
    set (s_in := ghost_publish (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))
                   (set_node (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))
                     (effect_node b ((x, Z.of_nat (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))) :: e))
                     (with_next_id (S (g_next_id (with_current_owner None (with_current (Some (sl_node sl)) s))))
                       (with_current_owner None (with_current (Some (sl_node sl)) s))))).
    destruct (ghost_publish_fields (S (g_next_id s))
                (set_node (S (g_next_id s)) (effect_node b ((x, Z.of_nat (S (g_next_id s))) :: e))
                  (with_next_id (S (g_next_id s)) (with_current_owner None (with_current (Some (sl_node sl)) s)))))
      as (Hgn & Hgo & Hge & Hgc & Hgco).
    assert (Hco_eq : current_owner s_in = Some (set_node (sl_node sl) (node_with_violated true d) s_in, None)).
    { apply current_owner_pure_memo; [exact Hgco | exact Hgc | | exact Hscope | exact Hkind | exact Hmode].
      change (g_nodes s_in) with (g_nodes (ghost_publish (S (g_next_id s))
        (set_node (S (g_next_id s)) (effect_node b ((x, Z.of_nat (S (g_next_id s))) :: e))
          (with_next_id (S (g_next_id s)) (with_current_owner None (with_current (Some (sl_node sl)) s)))))).
      rewrite Hgn; simpl. rewrite lookup_insert_ne; [exact Hd | exact Hne]. }
    rewrite Hco_eq; simpl.
    eexists. split_and!; [reflexivity | exact Hgo | exact Hge |].
    eexists. simpl. rewrite lookup_insert_eq. split; reflexivity.
  - unfold hosted, m_bind, m_modify, m_return. cbn [exec].
    unfold m_bind, m_modify, m_return.
    set (s_in := with_current_owner None (with_current (Some (sl_node sl)) s)).
    assert (Hco_eq : current_owner s_in = Some (set_node (sl_node sl) (node_with_violated true d) s_in, None)).
    { apply current_owner_pure_memo; [reflexivity | reflexivity | exact Hd | exact Hscope | exact Hkind | exact Hmode]. }
    rewrite Hco_eq; simpl.
    eexists. split_and!; [reflexivity|reflexivity|reflexivity|].
    eexists. simpl. rewrite lookup_insert_eq. split; reflexivity.
Qed.

Lemma sources_add_in_slots self src w w' :
  edge_match w ->
  sources_add self src w = Some w' ->
  src ∈ fst <$> source_slots (sources_of w' self).
Proof.
  intros Hm Hadd. unfold sources_add in Hadd.
  destruct (decide (fst <$> source_slots (sources_of w self) !! source_cursor (sources_of w self) = Some src)) as [Hc|Hc].
  - injection Hadd as <-.
    unfold sources_of, set_sources; simpl. rewrite lookup_insert_eq; simpl.
    destruct (source_slots (default empty_source_list (world_sources w !! self)) !!
              source_cursor (default empty_source_list (world_sources w !! self))) as [[s0 mh]|] eqn:E;
      unfold sources_of in Hc; rewrite E in Hc; simpl in Hc; simplify_eq.
    apply list_elem_of_fmap. exists (src, mh). split; [reflexivity|].
    eapply list_elem_of_lookup_2; exact E.
  - destruct (decide (0 < source_cursor (sources_of w self) /\
                      fst <$> source_slots (sources_of w self) !! pred (source_cursor (sources_of w self)) = Some src)) as [[Hpos Hp]|Hp].
    + injection Hadd as <-.
      destruct (source_slots (sources_of w self) !! pred (source_cursor (sources_of w self))) as [[s0 mh]|] eqn:E;
        simpl in Hp; simplify_eq.
      apply list_elem_of_fmap. exists (src, mh). split; [reflexivity|].
      eapply list_elem_of_lookup_2; exact E.
    + destruct (sources_end_run self w) as [w1|] eqn:Eend; [|discriminate].
      simpl in Hadd. injection Hadd as <-.
      destruct (sources_link_cases self src w1) as [[-> _]|[-> _]]; unfold sources_append;
        rewrite sources_of_set_observers, sources_of_set_sources, decide_True by done; simpl;
        rewrite fmap_app; apply elem_of_app; right; simpl; by left.
Qed.

(**md
**`T3`: Repeated `Get(k)` lookups for an existing slot reuse the exact same `sl_node` with zero node allocations, and tracking `sl_node` from any live caller preserves `world_reachable`, `slots_unique`, and `held_once`.**
*)
Theorem memotable_slot_sharing_and_dedup k sl body e s mt :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  mt_slots mt !! k = Some sl ->
  mt_create_slot k body e s mt = Some (s, mt, sl_node sl) /\
  (exists s',
     track (sl_node sl) s = Some (s', tt) /\
     world_reachable (g_edges s') /\
     slots_unique (g_edges s') /\
     (forall c, live_current s = Some c -> held_once c (observers_of (g_edges s') (sl_node sl)))).
Proof.
  intros Hinv Hlive Hslot.
  split.
  - unfold mt_create_slot. by rewrite Hlive, Hslot.
  - pose proof (mti_reachable s mt Hinv) as Hr.
    pose proof (reachable_well_formed _ Hr) as Hwf.
    unfold track.
    destruct (live_current s) as [c|] eqn:Elc.
    + destruct (coherent_add c (sl_node sl) (g_edges s) (proj1 Hwf)) as (w' & Hadd & _).
      rewrite Hadd. eexists. split; [reflexivity|].
      assert (Hge_gr : g_edges (ghost_read c (sl_node sl) (read_prefix (g_edges s) c) (with_edges w' s)) = w').
      { unfold ghost_read. case_match; reflexivity. }
      rewrite Hge_gr.
      assert (Hr' : world_reachable w') by (eapply reachable_add; [exact Hr|exact Hadd]).
      pose proof (reachable_well_formed _ Hr') as Hwf'.
      split_and!; [exact Hr'|exact (well_formed_slots_unique _ Hwf')|].
      intros c0 Hc0. injection Hc0 as <-.
      apply (well_formed_held_once w' c (sl_node sl) Hwf').
      exact (sources_add_in_slots c (sl_node sl) (g_edges s) w' (proj1 Hwf) Hadd).
    + exists s. split_and!; [reflexivity|exact Hr|exact (well_formed_slots_unique _ Hwf)|].
      intros c Hc. discriminate.
Qed.

(** ** Demonic payload eviction and unobserved key retirement (`T4`) *)

Definition mt_evict_payload (k : val) (mt : memotable_state) : option memotable_state :=
  if mt_disposed mt then None
  else
    match mt_slots mt !! k with
    | None => None
    | Some sl =>
      if bool_decide (sl_pins sl = 0) then
        match sl_payload sl with
        | SlotResident _ ms =>
          Some (mt_with_slots (<[k := slot_with_payload (SlotEvicted ms) sl]> (mt_slots mt)) mt)
        | _ => Some mt
        end
      else None
    end.

Lemma memotable_evict_payload_inv k s mt mt' :
  memotable_inv s mt ->
  mt_evict_payload k mt = Some mt' ->
  memotable_inv s mt'.
Proof.
  intros Hinv Hev. unfold mt_evict_payload in Hev.
  destruct (mt_disposed mt) eqn:Edisp; [discriminate|].
  destruct (mt_slots mt !! k) as [sl|] eqn:Esl; [|discriminate].
  destruct (bool_decide (sl_pins sl = 0)) eqn:Epin; [|discriminate].
  apply bool_decide_eq_true in Epin.
  destruct (sl_payload sl) as [|v ms|ms] eqn:Ep; simplify_eq; try exact Hinv.
  split.
  - exact (mti_reachable s mt Hinv).
  - exact (mti_next_id s mt Hinv).
  - exact (mti_active_bound s mt Hinv).
  - destruct (mti_owner s mt Hinv) as (y & Hy & Hacq & Hydisp & Hdc).
    exists y. split_and!; [exact Hy|exact Hacq|exact Hydisp|intros Hfalse; simpl in Hfalse; congruence].
  - intros k' sl' Hk'. simpl in Hk'. rewrite lookup_insert_Some in Hk'.
    destruct Hk' as [[<- <-]|[Hne Hk']].
    + pose proof (mti_slots s mt Hinv k sl Esl) as [Hswf Hact].
      destruct Hswf as (d & l & Hd & Hk1 & Hk2 & Hk3 & Hk4 & Hk5 & Hk6 & Hk7 & Hk8 & Hnon & Hrd).
      split.
      * exists d, l. simpl. split_and!; try assumption.
        -- intros Hst. specialize (Hnon Hst). congruence.
        -- intros Hst. specialize (Hrd Hst). rewrite Ep in Hrd.
           destruct (mt_cutoff mt) as [f|cmp]; simpl in Hrd;
             destruct ms as [st|]; simpl; try exact I; tauto.
      * simpl. intros Ha. specialize (Hact Ha). lia.
    + exact (mti_slots s mt Hinv k' sl' Hk').
  - intros k1 k2 sl1 sl2 Hk1 Hk2 Heq. simpl in Hk1, Hk2.
    rewrite lookup_insert_Some in Hk1, Hk2.
    destruct Hk1 as [[<- <-]|[Hne1 Hk1]], Hk2 as [[<- <-]|[Hne2 Hk2]]; simpl in Heq.
    + reflexivity.
    + exact (mti_nodes_inj s mt Hinv k k2 sl sl2 Esl Hk2 Heq).
    + exact (mti_nodes_inj s mt Hinv k1 k sl1 sl Hk1 Esl Heq).
    + exact (mti_nodes_inj s mt Hinv k1 k2 sl1 sl2 Hk1 Hk2 Heq).
Qed.

Definition mt_retire_key (k : val) (s : state) (mt : memotable_state) : option (state * memotable_state) :=
  if mt_disposed mt then None
  else
    match mt_slots mt !! k with
    | None => None
    | Some sl =>
      let n := sl_node sl in
      if bool_decide (sl_pins sl = 0) && negb (sl_refilling sl) &&
         node_idle s n && bool_decide (observer_count s n = 0) then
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

(**md
**`T4`: Retiring an unobserved (`observer_count = 0`), unpinned (`sl_pins = 0`), idle slot unlinks its child link from `mt_owner`, clears all upstream `SourceList` edges, preserves `memotable_inv` (`world_reachable` and `acq_ok`), and deletes `k` from `mt_slots`.**
*)
Theorem memotable_retire_key_preserves_coherent k sl s mt :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  mt_slots mt !! k = Some sl ->
  sl_pins sl = 0 ->
  sl_refilling sl = false ->
  node_idle s (sl_node sl) = true ->
  observer_count s (sl_node sl) = 0 ->
  exists s' mt',
    mt_retire_key k s mt = Some (s', mt') /\
    memotable_inv s' mt' /\
    mt_slots mt' !! k = None /\
    source_slots (sources_of (g_edges s') (sl_node sl)) = [] /\
    (forall src, sl_node sl ∉ observer_view (observers_of (g_edges s') src)).
Proof.
  intros Hinv Hlive Hslot Hpin0 Href0 Hidle Hobs0.
  pose proof (mti_owner s mt Hinv) as (y & Hy & Hacq & Hydisp & _).
  pose proof (mti_slots s mt Hinv k sl Hslot) as [(d & l & Hd & Hkind & Hmode & Hsc & Hndisp & Hlink & Hchild & Hlown & Hgen & _) _].
  destruct (Hgen y Hy) as [Hlgen Hlin].
  pose proof (mti_reachable s mt Hinv) as Hr.
  pose proof (reachable_well_formed _ Hr) as Hwf.
  destruct (direct_unlink_preserves_well_formed (sl_node sl) (g_edges s) Hwf)
    as (w' & Hclr & Hwf' & Hempty & Hno_obs & Hr_imp).
  pose proof (Hr_imp Hr) as Hr'.
  unfold mt_retire_key.
  rewrite Hlive, Hslot.
  rewrite (bool_decide_eq_true_2 _ Hpin0), Href0, Hidle, (bool_decide_eq_true_2 _ Hobs0); simpl.
  rewrite Hd, Hlink.
  set (s1 := set_node (sl_node sl) (node_with_link None (node_with_disposed true d)) s).
  assert (Hy1 : g_owners s1 !! mt_owner mt = Some y) by exact Hy.
  destruct (unlink_active_removes_child l (mt_owner mt) y s1 Hlown Hy1 Hlgen Hacq)
    as (Hunl & Hacq' & Hnot_in & Hrem_iff).
  rewrite Hunl; simpl.
  rewrite Hclr.
  eexists _, _. split_and!; [reflexivity| |apply lookup_delete_eq|exact Hempty|exact Hno_obs].
  split.
  - exact Hr'.
  - intros m dm Hdm. simpl in Hdm.
    rewrite lookup_insert_Some in Hdm.
    destruct Hdm as [[<- <-]|[Hne Hdm]].
    + exact (mti_next_id s mt Hinv _ _ Hd).
    + exact (mti_next_id s mt Hinv m dm Hdm).
  - intros m Hm. exact (mti_active_bound s mt Hinv m Hm).
  - exists (owner_without l y). simpl. rewrite lookup_insert_eq.
    split_and!; [reflexivity|exact Hacq'|exact Hydisp|intros Hfalse; simpl in Hfalse; congruence].
  - intros k' sl' Hk'. simpl in Hk'.
    rewrite lookup_delete_Some in Hk'. destruct Hk' as [Hne Hk'].
    assert (Hnode_ne : sl_node sl' <> sl_node sl).
    { intros Heq. apply Hne. symmetry. exact (mti_nodes_inj s mt Hinv k' k sl' sl Hk' Hslot Heq). }
    pose proof (mti_slots s mt Hinv k' sl' Hk') as [(d0 & l0 & Hd0 & Hk1 & Hk2 & Hk3 & Hk4 & Hk5 & Hk6 & Hk7 & Hk8 & Hk9 & Hk10) Hpin'].
    split.
    + exists d0, l0. simpl. rewrite lookup_insert_ne; [|symmetry; exact Hnode_ne].
      split_and!; try assumption.
      intros y' Hy'. rewrite lookup_insert_eq in Hy'. injection Hy' as <-.
      destruct (Hk8 y Hy) as [Hg0 Hin0].
      split; [exact Hg0|].
      apply Hrem_iff. split; [exact Hin0|].
      intros [Hch _]. rewrite Hk6, Hchild in Hch. exact (Hnode_ne Hch).
    + exact Hpin'.
  - intros k1 k2 sl1 sl2 Hk1 Hk2 Heq. simpl in Hk1, Hk2.
    rewrite lookup_delete_Some in Hk1, Hk2.
    exact (mti_nodes_inj s mt Hinv k1 k2 sl1 sl2 (proj2 Hk1) (proj2 Hk2) Heq).
Qed.

(** ** Passive whole-table disposal (`T5`, Ruling R3) *)

Fixpoint clear_slot_nodes (ns : list node_id) (s : state) : option state :=
  match ns with
  | [] => Some s
  | n :: rest =>
    match g_nodes s !! n with
    | None => None
    | Some d =>
      match sources_clear n (g_edges s) with
      | None => None
      | Some w' =>
        let s1 := with_edges w' (set_node n (node_with_link None (node_with_disposed true d)) s) in
        clear_slot_nodes rest s1
      end
    end
  end.

Definition mt_dispose (s : state) (mt : memotable_state) : option (state * memotable_state) :=
  if mt_disposed mt then Some (s, mt)
  else
    let pairs := map_to_list (mt_slots mt) in
    if forallb (fun p => bool_decide (sl_pins p.2 = 0) && negb (sl_refilling p.2) && node_idle s (sl_node p.2)) pairs then
      match g_owners s !! mt_owner mt with
      | None => None
      | Some y =>
        match clear_slot_nodes (sl_node ∘ snd <$> pairs) s with
        | None => None
        | Some s1 =>
          let s2 := with_owners (<[mt_owner mt := owner_retired (owner_detached y)]> (g_owners s1)) s1 in
          Some (s2, {| mt_owner := mt_owner mt; mt_disposed := true;
                       mt_cutoff := mt_cutoff mt; mt_cycle := mt_cycle mt; mt_slots := ∅ |})
        end
      end
    else None.

Definition mt_check_disposed_get (mt : memotable_state) : option outcome :=
  if mt_disposed mt then Some (Fail disposed_table_failure) else None.

Lemma sources_clear_preserves_other_empty self c w w' :
  edge_match w ->
  c <> self ->
  source_slots (sources_of w c) = [] ->
  sources_clear self w = Some w' ->
  source_slots (sources_of w' c) = [].
Proof.
  intros Hm Hne Hemp Hclr.
  destruct (sources_trim_from_ok self 0 w Hm) as (w'' & Htr & _ & _ & _ & Hother & _).
  unfold sources_clear in Hclr. rewrite Htr in Hclr; simpl in Hclr. injection Hclr as <-.
  assert (Hso_ne : sources_of (set_sources self {| source_slots := source_slots (sources_of w'' self); source_cursor := 0 |} w'') c =
                   sources_of w'' c).
  { unfold sources_of, set_sources; simpl. rewrite lookup_insert_ne; [reflexivity | symmetry; exact Hne]. }
  rewrite Hso_ne.
  destruct (source_slots (sources_of w'' c)) as [|[s0 mh0] rest] eqn:E; [reflexivity|].
  destruct (Hother c 0 Hne) as [Hfst _].
  unfold slot_at in Hfst. rewrite E, Hemp in Hfst; simpl in Hfst. discriminate.
Qed.

Lemma clear_slot_nodes_preserves_empty (ns : list node_id) (c : node_id) (s s' : state) :
  c ∉ ns ->
  world_reachable (g_edges s) ->
  source_slots (sources_of (g_edges s) c) = [] ->
  clear_slot_nodes ns s = Some s' ->
  source_slots (sources_of (g_edges s') c) = [].
Proof.
  revert s. induction ns as [|n rest IH]; intros s Hnotin Hr Hemp Hclr; simpl in Hclr.
  - injection Hclr as <-. exact Hemp.
  - apply not_elem_of_cons in Hnotin as [Hne Hnotin].
    destruct (g_nodes s !! n) as [d|]; [|discriminate].
    destruct (sources_clear n (g_edges s)) as [w1|] eqn:Eclr; [|discriminate].
    pose proof (reachable_well_formed _ Hr) as [Hm _].
    assert (Hemp1 : source_slots (sources_of w1 c) = [])
      by exact (sources_clear_preserves_other_empty n c (g_edges s) w1 Hm Hne Hemp Eclr).
    assert (Hr1 : world_reachable w1) by (eapply reachable_clear; [exact Hr|exact Eclr]).
    exact (IH (with_edges w1 (set_node n (node_with_link None (node_with_disposed true d)) s)) Hnotin Hr1 Hemp1 Hclr).
Qed.

Lemma clear_slot_nodes_ok (ns : list node_id) (s : state) :
  NoDup ns ->
  world_reachable (g_edges s) ->
  (forall n, n ∈ ns -> is_Some (g_nodes s !! n)) ->
  (forall m d, g_nodes s !! m = Some d -> m <= g_next_id s) ->
  exists s',
    clear_slot_nodes ns s = Some s' /\
    world_reachable (g_edges s') /\
    (forall m d, g_nodes s' !! m = Some d -> m <= g_next_id s') /\
    g_next_id s' = g_next_id s /\
    g_owners s' = g_owners s /\
    g_queue s' = g_queue s /\
    g_queue_head s' = g_queue_head s /\
    g_flush_owed s' = g_flush_owed s /\
    g_flushing s' = g_flushing s /\
    g_running s' = g_running s /\
    g_checking s' = g_checking s /\
    (forall n, n ∈ ns ->
       source_slots (sources_of (g_edges s') n) = [] /\
       (forall src, n ∉ observer_view (observers_of (g_edges s') src))).
Proof.
  revert s. induction ns as [|n rest IH]; intros s Hnd Hr Hdom Hnid.
  - exists s. split_and!; try reflexivity; try assumption.
    intros n Hin. inversion Hin.
  - inversion Hnd as [|? ? Hnotin Hnd_rest]; subst.
    destruct (Hdom n ltac:(left)) as [d Hd].
    pose proof (reachable_well_formed _ Hr) as Hwf.
    destruct (direct_unlink_preserves_well_formed n (g_edges s) Hwf)
      as (w1 & Hclr & _ & Hempty1 & _ & Hr_imp).
    pose proof (Hr_imp Hr) as Hr1.
    simpl. rewrite Hd, Hclr.
    set (s1 := with_edges w1 (set_node n (node_with_link None (node_with_disposed true d)) s)).
    assert (Hdom_rest : forall m, m ∈ rest -> is_Some (g_nodes s1 !! m)).
    { intros m Hm. assert (Hne : n <> m) by (intros ->; contradiction).
      simpl. rewrite lookup_insert_ne; [|exact Hne]. apply Hdom. by right. }
    assert (Hnid1 : forall m dm, g_nodes s1 !! m = Some dm -> m <= g_next_id s1).
    { intros m dm Hdm. simpl in Hdm. rewrite lookup_insert_Some in Hdm.
      destruct Hdm as [[<- <-]|[Hne Hdm]]; simpl.
      - exact (Hnid n d Hd).
      - exact (Hnid m dm Hdm). }
    destruct (IH s1 Hnd_rest Hr1 Hdom_rest Hnid1)
      as (s' & Hrest & Hr' & Hnid' & Hnx & Hown & Hq & Hqh & Hfo & Hfl & Hrun & Hchk & Hcleared).
    exists s'. split_and!; try assumption; try congruence.
    intros m Hm. apply elem_of_cons in Hm as [->|Hm]; [|exact (Hcleared m Hm)].
    assert (Hemp_final : source_slots (sources_of (g_edges s') n) = [])
      by exact (clear_slot_nodes_preserves_empty rest n s1 s' Hnotin Hr1 Hempty1 Hrest).
    split; [exact Hemp_final|].
    intros src Hin.
    pose proof (reachable_well_formed _ Hr') as Hwf'.
    apply (held_iff_slot (g_edges s') n src Hwf') in Hin.
    rewrite Hemp_final in Hin; simpl in Hin. inversion Hin.
Qed.

Lemma nodup_slot_nodes_aux s mt (l : list (val * slot_entry)) :
  memotable_inv s mt ->
  NoDup (fst <$> l) ->
  (forall k sl, (k, sl) ∈ l -> mt_slots mt !! k = Some sl) ->
  NoDup (sl_node ∘ snd <$> l).
Proof.
  intros Hinv. induction l as [|[k sl] rest IH]; intros Hnd Hsub; simpl.
  - apply NoDup_nil_2.
  - inversion Hnd as [|? ? Hnotin Hnd_rest]; subst.
    apply NoDup_cons_2.
    + intros Hin. apply list_elem_of_fmap in Hin as ([k' sl'] & Heq & Hin').
      simpl in Heq.
      assert (Hk : mt_slots mt !! k = Some sl) by (apply Hsub; left).
      assert (Hk' : mt_slots mt !! k' = Some sl') by (apply Hsub; by right).
      assert (k' = k) as -> by exact (mti_nodes_inj s mt Hinv k' k sl' sl Hk' Hk (symmetry Heq)).
      apply Hnotin. apply list_elem_of_fmap. exists (k, sl'). split; [reflexivity|exact Hin'].
    + apply IH; [exact Hnd_rest|]. intros k' sl' Hin'. apply Hsub. by right.
Qed.

(**md
**`T5`: Passive `mt_dispose` (Ruling R3) is idempotent, detaches `mt_owner` without modifying `g_queue`, `g_flush_owed`, or `g_flushing`, leaves zero upstream edges on all former slot nodes, preserves `memotable_inv`, and causes subsequent reads to fail with `disposed_table_failure`.**
*)
Theorem memotable_dispose_passive_teardown s mt :
  memotable_inv s mt ->
  (forall k sl, mt_slots mt !! k = Some sl ->
     sl_pins sl = 0 /\ sl_refilling sl = false /\ node_idle s (sl_node sl) = true) ->
  exists s' mt',
    mt_dispose s mt = Some (s', mt') /\
    memotable_inv s' mt' /\
    mt_disposed mt' = true /\
    mt_slots mt' = ∅ /\
    g_queue s' = g_queue s /\
    g_queue_head s' = g_queue_head s /\
    g_flush_owed s' = g_flush_owed s /\
    g_flushing s' = g_flushing s /\
    mt_dispose s' mt' = Some (s', mt') /\
    mt_check_disposed_get mt' = Some (Fail disposed_table_failure) /\
    (forall k sl, mt_slots mt !! k = Some sl ->
       source_slots (sources_of (g_edges s') (sl_node sl)) = [] /\
       (forall src, sl_node sl ∉ observer_view (observers_of (g_edges s') src))).
Proof.
  intros Hinv Hall.
  destruct (mt_disposed mt) eqn:Edisp.
  - destruct (mti_owner s mt Hinv) as (y & Hy & _ & _ & Hempty_disp).
    destruct (Hempty_disp Edisp) as [Hslots0 _].
    exists s, mt. unfold mt_dispose at 1. rewrite Edisp.
    split_and!; try reflexivity; try assumption.
    + unfold mt_dispose. by rewrite Edisp.
    + unfold mt_check_disposed_get. by rewrite Edisp.
    + intros k sl Hk. rewrite Hslots0, lookup_empty in Hk. discriminate.
  - destruct (mti_owner s mt Hinv) as (y & Hy & _ & _ & _).
    set (pairs := map_to_list (mt_slots mt)).
    assert (Hfb : forallb (fun p => bool_decide (sl_pins p.2 = 0) && negb (sl_refilling p.2) && node_idle s (sl_node p.2)) pairs = true).
    { apply Is_true_eq_true, forallb_True, Forall_forall. intros [k sl] Hin.
      apply elem_of_map_to_list in Hin.
      destruct (Hall k sl Hin) as (Hp & Hr0 & Hid).
      apply Is_true_eq_left. simpl. by rewrite (bool_decide_eq_true_2 _ Hp), Hr0, Hid. }
    assert (Hnd : NoDup (sl_node ∘ snd <$> pairs)).
    { apply (nodup_slot_nodes_aux s mt pairs Hinv (NoDup_fst_map_to_list (mt_slots mt))).
      intros k sl Hin. by apply elem_of_map_to_list. }
    assert (Hdom : forall n, n ∈ (sl_node ∘ snd <$> pairs) -> is_Some (g_nodes s !! n)).
    { intros n Hin. apply list_elem_of_fmap in Hin as ([k sl] & -> & Hin).
      apply elem_of_map_to_list in Hin.
      pose proof (mti_slots s mt Hinv k sl Hin) as [(d & _ & Hd & _) _].
      simpl. eauto. }
    destruct (clear_slot_nodes_ok (sl_node ∘ snd <$> pairs) s Hnd (mti_reachable s mt Hinv) Hdom (mti_next_id s mt Hinv))
      as (s1 & Hclr & Hr1 & Hnid1 & Hnx & Hown1 & Hq1 & Hqh1 & Hfo1 & Hfl1 & Hrun1 & Hchk1 & Hcleared).
    unfold mt_dispose. rewrite Edisp. fold pairs. rewrite Hfb, Hy, Hclr.
    eexists _, _. split_and!; [reflexivity| |reflexivity|reflexivity|exact Hq1|exact Hqh1|exact Hfo1|exact Hfl1|reflexivity|reflexivity|].
    + split.
      * exact Hr1.
      * exact Hnid1.
      * intros m Hm. simpl in Hm |- *. rewrite Hrun1, Hchk1 in Hm. rewrite Hnx.
        exact (mti_active_bound s mt Hinv m Hm).
      * exists (owner_retired (owner_detached y)). simpl. rewrite lookup_insert_eq.
        split_and!; [reflexivity| |reflexivity|intros _; split; reflexivity].
        split; simpl; try apply SSorted_nil; try apply Forall_nil_2; reflexivity.
      * intros k sl Hk. simpl in Hk. rewrite lookup_empty in Hk. discriminate.
      * intros k1 k2 sl1 sl2 Hk1. simpl in Hk1. rewrite lookup_empty in Hk1. discriminate.
    + intros k sl Hk. apply Hcleared. apply list_elem_of_fmap.
      exists (k, sl). split; [reflexivity|by apply elem_of_map_to_list].
Qed.

(** ** Pin / unpin helpers *)

Definition mt_pin_slot (k : val) (mt : memotable_state) : option memotable_state :=
  match mt_slots mt !! k with
  | None => None
  | Some sl => Some (mt_with_slots (<[k := slot_with_pins (S (sl_pins sl)) sl]> (mt_slots mt)) mt)
  end.

Definition mt_unpin_slot (k : val) (mt : memotable_state) : option memotable_state :=
  match mt_slots mt !! k with
  | None => None
  | Some sl => Some (mt_with_slots (<[k := slot_with_pins (pred (sl_pins sl)) sl]> (mt_slots mt)) mt)
  end.

Lemma memotable_pin_slot_inv k s mt mt' :
  memotable_inv s mt ->
  mt_disposed mt = false ->
  mt_pin_slot k mt = Some mt' ->
  memotable_inv s mt'.
Proof.
  intros Hinv Hlive Hpin. unfold mt_pin_slot in Hpin.
  destruct (mt_slots mt !! k) as [sl|] eqn:Esl; [|discriminate].
  injection Hpin as <-.
  split.
  - exact (mti_reachable s mt Hinv).
  - exact (mti_next_id s mt Hinv).
  - exact (mti_active_bound s mt Hinv).
  - destruct (mti_owner s mt Hinv) as (y & Hy & Hacq & Hydisp & _).
    exists y. split_and!; [exact Hy|exact Hacq|exact Hydisp|intros Hf; simpl in Hf; congruence].
  - intros k' sl' Hk'. simpl in Hk'. rewrite lookup_insert_Some in Hk'.
    destruct Hk' as [[<- <-]|[Hne Hk']].
    + pose proof (mti_slots s mt Hinv k sl Esl) as [Hswf _].
      split; [exact Hswf | intros _; simpl; lia].
    + exact (mti_slots s mt Hinv k' sl' Hk').
  - intros k1 k2 sl1 sl2 Hk1 Hk2 Heq. simpl in Hk1, Hk2.
    rewrite lookup_insert_Some in Hk1, Hk2.
    destruct Hk1 as [[<- <-]|[Hne1 Hk1]], Hk2 as [[<- <-]|[Hne2 Hk2]]; simpl in Heq.
    + reflexivity.
    + exact (mti_nodes_inj s mt Hinv k k2 sl sl2 Esl Hk2 Heq).
    + exact (mti_nodes_inj s mt Hinv k1 k sl1 sl Hk1 Esl Heq).
    + exact (mti_nodes_inj s mt Hinv k1 k2 sl1 sl2 Hk1 Hk2 Heq).
Qed.

(** ** Layer 2: Hosted `Clean` refill, `Dirty` stamp cutoff, and `ResolveCheck` skip (`T6`, `T7`, `T8`, `T11`) *)

Definition mt_refill_clean (fuel : nat) (k : val) (s : state) (mt : memotable_state)
    : option (state * memotable_state * outcome) :=
  match mt_slots mt !! k with
  | None => None
  | Some sl =>
    let n := sl_node sl in
    match sl_payload sl, g_nodes s !! n with
    | SlotEvicted ms, Some d =>
      if decide (n_freshness d = Clean /\ n_status d = StNone /\ 0 < sl_pins sl) then
        let s1 := with_running (n :: g_running s) (with_edges (sources_begin_run n (g_edges s)) s) in
        match hosted n (exec fuel (without_prev (n_env d)) (n_body d)) s1 with
        | None => None
        | Some (s2, raw_res) =>
          match g_nodes s2 !! n with
          | None => None
          | Some d1 =>
            let res := if n_violated d1 then Fail pure_scope_failure else raw_res in
            match (if n_disposed d1 then sources_clear n (g_edges s2) else sources_end_run n (g_edges s2)) with
            | None => None
            | Some w3 =>
              let s3 := with_running (tail (g_running s2)) (with_edges w3 s2) in
              match res with
              | Ok v =>
                match mt_cutoff mt with
                | CutoffStamp stamp_of =>
                  match stamp_of v with
                  | Ok st =>
                    let s4 := set_node n (node_with_value v d1) s3 in
                    let sl' := slot_with_refilling false (slot_with_payload (SlotResident v (Some st)) sl) in
                    let mt' := mt_with_slots (<[k := sl']> (mt_slots mt)) mt in
                    match ms with
                    | Some st0 =>
                      if decide (st = st0) then Some (s4, mt', Ok v)
                      else
                        match notify_dirty_except fuel n (g_current s4) s4 with
                        | Some s5 => Some (s5, mt', Ok v)
                        | None => None
                        end
                    | None => Some (s4, mt', Ok v)
                    end
                  | Fail err =>
                    let s4 := set_node n (node_with_violated false (node_with_status StError (node_with_failure (Some err) d1))) s3 in
                    let sl' := slot_with_refilling false (slot_with_payload SlotNonValue sl) in
                    let mt' := mt_with_slots (<[k := sl']> (mt_slots mt)) mt in
                    match notify_dirty_except fuel n (g_current s4) s4 with
                    | Some s5 => Some (s5, mt', Fail err)
                    | None => None
                    end
                  end
                | CutoffComparer _ =>
                  let s4 := set_node n (node_with_value v d1) s3 in
                  let sl' := slot_with_refilling false (slot_with_payload (SlotResident v None) sl) in
                  let mt' := mt_with_slots (<[k := sl']> (mt_slots mt)) mt in
                  Some (s4, mt', Ok v)
                end
              | Fail err =>
                let s4 := set_node n (node_with_violated false (node_with_status StError (node_with_failure (Some err) d1))) s3 in
                let sl' := slot_with_refilling false (slot_with_payload SlotNonValue sl) in
                let mt' := mt_with_slots (<[k := sl']> (mt_slots mt)) mt in
                match notify_dirty_except fuel n (g_current s4) s4 with
                | Some s5 => Some (s5, mt', Fail err)
                | None => None
                end
              end
            end
          end
        end
      else None
    | _, _ => None
    end
  end.

(**md
**`T7`: When `k` is `Clean` with `n_status = StNone` and `SlotEvicted ms` (including when `n_unannounced = true` from `#302`), deterministic `mt_refill_clean` restores `SlotResident`, preserves `n_freshness = Clean`, `n_unannounced`, `n_runs`, `g_queue`, and `g_flush_owed`, and emits zero observer marks.**
*)
Theorem refill_clean_preserves_graph_and_unannounced fuel k sl d ms s s_body v mt :
  mt_slots mt !! k = Some sl ->
  sl_payload sl = SlotEvicted ms ->
  0 < sl_pins sl ->
  g_nodes s !! sl_node sl = Some d ->
  n_freshness d = Clean ->
  n_status d = StNone ->
  n_disposed d = false ->
  n_violated d = false ->
  hosted (sl_node sl) (exec fuel (without_prev (n_env d)) (n_body d))
    (with_running (sl_node sl :: g_running s) (with_edges (sources_begin_run (sl_node sl) (g_edges s)) s))
    = Some (s_body, Ok v) ->
  g_nodes s_body !! sl_node sl = Some d ->
  g_queue s_body = g_queue s ->
  g_flush_owed s_body = g_flush_owed s ->
  edge_match (g_edges s_body) ->
  (forall f, mt_cutoff mt = CutoffStamp f ->
     exists st, f v = Ok st /\ (forall st0, ms = Some st0 -> st = st0)) ->
  exists s' mt' d' ms',
    mt_refill_clean fuel k s mt = Some (s', mt', Ok v) /\
    mt_slots mt' !! k = Some (slot_with_refilling false (slot_with_payload (SlotResident v ms') sl)) /\
    g_nodes s' !! sl_node sl = Some d' /\
    n_value d' = v /\
    n_freshness d' = Clean /\
    n_unannounced d' = n_unannounced d /\
    n_runs d' = n_runs d /\
    g_queue s' = g_queue s /\
    g_flush_owed s' = g_flush_owed s.
Proof.
  intros Hslot Hev Hpin Hd Hclean Hstat Hndisp Hnviol Hexec Hd_body Hq_body Hfo_body Hm_body Hstamp.
  destruct (sources_end_run_ok (sl_node sl) (g_edges s_body) Hm_body) as (w3 & Hend & _).
  unfold mt_refill_clean.
  rewrite Hslot, Hev, Hd.
  rewrite decide_True; [|split_and!; assumption].
  rewrite Hexec, Hd_body, Hnviol, Hndisp, Hend.
  destruct (mt_cutoff mt) as [f|cmp] eqn:Ecut.
  - destruct (Hstamp f eq_refl) as (st & Hst & Hms_eq).
    rewrite Hst.
    destruct ms as [st0|].
    + specialize (Hms_eq st0 eq_refl). subst st0.
      rewrite decide_True by reflexivity.
      eexists _, _, _, (Some st).
      split_and!; [reflexivity | simpl; apply lookup_insert_eq | unfold set_node; simpl; apply lookup_insert_eq | ..];
        simpl; try reflexivity; congruence.
    + eexists _, _, _, (Some st).
      split_and!; [reflexivity | simpl; apply lookup_insert_eq | unfold set_node; simpl; apply lookup_insert_eq | ..];
        simpl; try reflexivity; congruence.
  - eexists _, _, _, None.
    split_and!; [reflexivity | simpl; apply lookup_insert_eq | unfold set_node; simpl; apply lookup_insert_eq | ..];
      simpl; try reflexivity; congruence.
Qed.

Definition eval_slot_recompute_outcome
    (cm : cutoff_mode) (prev_status : status) (prev_failure : option val)
    (prev_payload : slot_payload) (body_res : outcome)
    : bool * slot_payload * status * option val :=
  match body_res with
  | Fail y =>
    let moved := bool_decide (StError <> prev_status \/ Some y <> prev_failure) in
    (moved, SlotNonValue, StError, Some y)
  | Ok v =>
    match cm with
    | CutoffStamp stamp_of =>
      match stamp_of v with
      | Fail y =>
        let moved := bool_decide (StError <> prev_status \/ Some y <> prev_failure) in
        (moved, SlotNonValue, StError, Some y)
      | Ok st =>
        let moved :=
          if decide (prev_status <> StNone) then true
          else
            match prev_payload with
            | SlotResident _ (Some st0) | SlotEvicted (Some st0) => bool_decide (st <> st0)
            | _ => true
            end in
        (moved, SlotResident v (Some st), StNone, None)
      end
    | CutoffComparer cmp =>
      match cmp with
      | CmpThrows y =>
        let moved := bool_decide (StError <> prev_status \/ Some y <> prev_failure) in
        (moved, SlotNonValue, StError, Some y)
      | CmpNever =>
        (true, SlotResident v None, StNone, None)
      | CmpEq =>
        let moved :=
          if decide (prev_status <> StNone) then true
          else
            match prev_payload with
            | SlotResident prev_v _ => bool_decide (v <> prev_v)
            | SlotEvicted _ | SlotNonValue => true
            end in
        (moved, SlotResident v None, StNone, None)
      end
    end
  end.

Definition mt_recompute_dirty (fuel : nat) (k : val) (s : state) (mt : memotable_state)
    : option (state * memotable_state * bool) :=
  match mt_slots mt !! k with
  | None => None
  | Some sl =>
    let n := sl_node sl in
    match g_nodes s !! n with
    | None => None
    | Some d =>
      let prev_status := n_status d in
      let prev_failure := n_failure d in
      let prev_payload := sl_payload sl in
      let s0 := set_node n (node_with_runs (S (n_runs d))
                  (node_with_failure None (node_with_status StNone
                    (node_with_unannounced false (node_with_freshness Clean d))))) s in
      let s1 := with_running (n :: g_running s0)
                  (ghost_run_start n (with_edges (sources_begin_run n (g_edges s0)) s0)) in
      match hosted n (exec fuel (without_prev (n_env d)) (n_body d)) s1 with
      | None => None
      | Some (s2, raw_res) =>
        match g_nodes s2 !! n with
        | None => None
        | Some d1 =>
          let res := if n_violated d1 then Fail pure_scope_failure else raw_res in
          match (if n_disposed d1 then sources_clear n (g_edges s2) else sources_end_run n (g_edges s2)) with
          | None => None
          | Some w3 =>
            let s3 := with_running (tail (g_running s2)) (with_edges w3 s2) in
            let '(moved, next_payload, next_status, next_fail) :=
              eval_slot_recompute_outcome (mt_cutoff mt) prev_status prev_failure prev_payload res in
            let d2 :=
              match res, next_status with
              | Ok v, StNone =>
                node_with_violated false (node_with_published true (node_with_value v d1))
              | _, _ =>
                node_with_violated false (node_with_status next_status (node_with_failure next_fail d1))
              end in
            let s4 := ghost_run_end n (g_current s3) moved (set_node n d2 s3) in
            let mt' := mt_with_slots (<[k := slot_with_payload next_payload sl]> (mt_slots mt)) mt in
            match (if moved then
                     match notify_dirty_except fuel n (g_current s4) s4 with
                     | None => None
                     | Some s5 =>
                       let s6 :=
                         if bool_decide (g_batch_depth s5 = 0) && negb (g_flushing s5) && live_queue s5
                         then with_flush_owed true s5 else s5 in
                       Some s6
                     end
                   else Some s4) with
            | None => None
            | Some s7 =>
              match g_nodes s7 !! n with
              | None => None
              | Some d3 =>
                let s8 :=
                  if decide (n_freshness d3 = Clean) then s7
                  else if f_unannounced (g_flags s7) then set_node n (node_with_unannounced true d3) s7
                  else s7 in
                Some (s8, mt', moved)
              end
            end
          end
        end
      end
    end
  end.

(**md
**`T8`: `eval_slot_recompute_outcome` cuts off across eviction (`moved = false`) iff `CutoffStamp` produces an equal stamp on a previously ready (`StNone`) slot; `CutoffComparer` on an evicted slot and any transition out of `StError` / `StPending` (`SlotNonValue`) conservatively announce `moved = true`.**
*)
Theorem recompute_evicted_cutoff_sound :
  (forall stamp_of prev_fail s0 v' st',
     stamp_of v' = Ok st' ->
     eval_slot_recompute_outcome (CutoffStamp stamp_of) StNone prev_fail (SlotEvicted (Some s0)) (Ok v') =
       (bool_decide (st' <> s0), SlotResident v' (Some st'), StNone, None)) /\
  (forall prev_fail v',
     eval_slot_recompute_outcome (CutoffComparer CmpEq) StNone prev_fail (SlotEvicted None) (Ok v') =
       (true, SlotResident v' None, StNone, None)) /\
  (forall stamp_of prev_status prev_fail v' st',
     prev_status <> StNone ->
     stamp_of v' = Ok st' ->
     eval_slot_recompute_outcome (CutoffStamp stamp_of) prev_status prev_fail SlotNonValue (Ok v') =
       (true, SlotResident v' (Some st'), StNone, None)).
Proof.
  split_and!.
  - intros stamp_of prev_fail s0 v' st' Hst.
    unfold eval_slot_recompute_outcome. rewrite Hst.
    rewrite decide_False by congruence. reflexivity.
  - intros prev_fail v'.
    unfold eval_slot_recompute_outcome.
    rewrite decide_False by congruence. reflexivity.
  - intros stamp_of prev_status prev_fail v' st' Hne Hst.
    unfold eval_slot_recompute_outcome. rewrite Hst.
    rewrite decide_True by exact Hne. reflexivity.
Qed.

(**md
**`T6`: Master `memotable_inv` preservation across `mt_new`, `mt_create_slot`, `mt_evict_payload`, `mt_retire_key`, `mt_pin_slot`, and `mt_dispose`.**
*)
Theorem memotable_inv_preserved :
  (forall s o cutoff cycle,
     world_reachable (g_edges s) ->
     (forall n d, g_nodes s !! n = Some d -> n <= g_next_id s) ->
     (forall n, (n ∈ g_running s \/ n ∈ g_checking s) -> n <= g_next_id s) ->
     g_owners s !! o = Some (new_owner 0 (Some root_owner_id) false) ->
     memotable_inv s (mt_new o cutoff cycle)) /\
  (forall k body e s mt s' mt' n,
     memotable_inv s mt ->
     mt_create_slot k body e s mt = Some (s', mt', n) ->
     memotable_inv s' mt') /\
  (forall k s mt mt',
     memotable_inv s mt ->
     mt_evict_payload k mt = Some mt' ->
     memotable_inv s mt') /\
  (forall k sl s mt,
     memotable_inv s mt ->
     mt_disposed mt = false ->
     mt_slots mt !! k = Some sl ->
     sl_pins sl = 0 -> sl_refilling sl = false ->
     node_idle s (sl_node sl) = true -> observer_count s (sl_node sl) = 0 ->
     exists s' mt', mt_retire_key k s mt = Some (s', mt') /\ memotable_inv s' mt') /\
  (forall k s mt mt',
     memotable_inv s mt -> mt_disposed mt = false ->
     mt_pin_slot k mt = Some mt' -> memotable_inv s mt') /\
  (forall s mt,
     memotable_inv s mt ->
     (forall k sl, mt_slots mt !! k = Some sl ->
        sl_pins sl = 0 /\ sl_refilling sl = false /\ node_idle s (sl_node sl) = true) ->
     exists s' mt', mt_dispose s mt = Some (s', mt') /\ memotable_inv s' mt').
Proof.
  split_and!.
  - exact memotable_inv_new.
  - intros k body e s mt s' mt' n Hinv Hcr.
    destruct (mt_disposed mt) eqn:Edisp.
    + unfold mt_create_slot in Hcr. rewrite Edisp in Hcr. discriminate.
    + destruct (memotable_create_slot_pure_caller_ok k body e s mt Hinv Edisp)
        as (s1 & mt1 & n1 & Hcr1 & Hinv1 & _).
      rewrite Hcr in Hcr1. injection Hcr1 as <- <- <-. exact Hinv1.
  - exact memotable_evict_payload_inv.
  - intros k sl s mt Hinv Hlive Hsl Hp Hr Hi Ho.
    destruct (memotable_retire_key_preserves_coherent k sl s mt Hinv Hlive Hsl Hp Hr Hi Ho)
      as (s' & mt' & Hret & Hinv' & _).
    eauto.
  - exact memotable_pin_slot_inv.
  - intros s mt Hinv Hall.
    destruct (memotable_dispose_passive_teardown s mt Hinv Hall) as (s' & mt' & Hdisp & Hinv' & _).
    eauto.
Qed.

Lemma resolve_walk_clean_sources n :
  forall i fuel s d,
    length (source_slots (sources_of (g_edges s) n)) - i < fuel ->
    g_nodes s !! n = Some d ->
    n_freshness d = Check ->
    (forall src mh, (src, mh) ∈ source_slots (sources_of (g_edges s) n) ->
       exists ds, g_nodes s !! src = Some ds /\ stale_live ds = false) ->
    resolve_walk fuel n i s = Some (s, tt).
Proof.
  intros i fuel. revert i.
  induction fuel as [|f IH]; intros i s d Hfuel Hd Hchk Hall; [lia|].
  cbn [resolve_walk]. unfold m_bind, get_node, m_get, m_return.
  rewrite Hd. rewrite decide_True by exact Hchk.
  destruct (source_slots (sources_of (g_edges s) n) !! i) as [[src mh]|] eqn:Eslot.
  - assert (Hin : (src, mh) ∈ source_slots (sources_of (g_edges s) n))
      by (eapply list_elem_of_lookup_2; exact Eslot).
    destruct (Hall src mh Hin) as (ds & Hds & Hclean_src).
    destruct f as [|f']; [apply lookup_lt_Some in Eslot; lia|].
    assert (Hupd : update_if_necessary (S f') src s = Some (s, tt)).
    { cbn [update_if_necessary]. unfold m_bind, get_node, m_return.
      rewrite Hds. destruct (n_kind ds); try reflexivity. rewrite Hclean_src. reflexivity. }
    rewrite Hupd; simpl. rewrite Hd, Hds; simpl.
    rewrite decide_False; [|intros (_ & Hbad & _); congruence].
    simpl. apply (IH (S i) s d); [apply lookup_lt_Some in Eslot; lia | exact Hd | exact Hchk | exact Hall].
  - assert (Hsh : slot_holds stale_live s n = false).
    { unfold slot_holds. generalize Hall. clear.
      induction (source_slots (sources_of (g_edges s) n)) as [|[src0 mh0] rest0 IH0]; intros Hall0; simpl; [reflexivity|].
      destruct (Hall0 src0 mh0 ltac:(left)) as (ds0 & Hds0 & Hcl0).
      rewrite Hds0, Hcl0; simpl.
      apply IH0. intros s1 m1 Hin1. exact (Hall0 s1 m1 ltac:(by right)). }
    rewrite Hsh. reflexivity.
Qed.

(**md
**`T11`: When an evicted slot (`SlotEvicted ms`) is in `Check` and all of its upstream sources are settled/clean (`stale_live = false`), `Engine.refresh` transitions the slot from `Check` to `Clean` while keeping `n_runs` unchanged and leaving `sl_payload = SlotEvicted ms` (`0` `compute k` invocations).**
*)
Theorem resolve_check_evicted_cutoff_no_refill f k sl ms d s mt :
  mt_slots mt !! k = Some sl ->
  sl_payload sl = SlotEvicted ms ->
  g_nodes s !! sl_node sl = Some d ->
  n_freshness d = Check ->
  sl_node sl ∉ g_checking s ->
  sl_node sl ∉ g_running s ->
  length (source_slots (sources_of (g_edges s) (sl_node sl))) < f ->
  (forall src mh, (src, mh) ∈ source_slots (sources_of (g_edges s) (sl_node sl)) ->
     exists ds, g_nodes s !! src = Some ds /\ stale_live ds = false) ->
  exists s' d',
    refresh (S f) (sl_node sl) s = Some (s', tt) /\
    g_nodes s' !! sl_node sl = Some d' /\
    n_freshness d' = Clean /\
    n_unannounced d' = false /\
    n_runs d' = n_runs d /\
    sl_payload sl = SlotEvicted ms.
Proof.
  intros Hslot Hev Hd Hchk Hnchk Hnrun Hlen Hall.
  cbn [refresh]. unfold m_bind, m_get, get_node, push_checking, pop_checking, modify_node, set_node, m_modify, m_return.
  rewrite decide_False by exact Hnchk.
  rewrite decide_False by exact Hnrun.
  rewrite Hd. rewrite decide_True by exact Hchk. simpl.
  set (s_chk := with_checking (sl_node sl :: g_checking s) s).
  assert (Hwalk : resolve_walk f (sl_node sl) 0 s_chk = Some (s_chk, tt)).
  { apply (resolve_walk_clean_sources (sl_node sl) 0 f s_chk d); [simpl; lia | exact Hd | exact Hchk | exact Hall]. }
  rewrite Hwalk; simpl. rewrite Hd. rewrite decide_True by exact Hchk.
  simpl. rewrite Hd; simpl. rewrite lookup_insert_eq.
  rewrite decide_False by discriminate.
  eexists _, _.
  split_and!; [reflexivity | simpl; apply lookup_insert_eq | reflexivity | reflexivity | reflexivity | exact Hev].
Qed.

(** ** Multi-round reactive simulation and quiescent convergence (`T9a`, `T9b`, `T10`, `T12`) *)

Inductive r_outcome (A : Type) :=
  | ROk (a : A)
  | RFail (err : Z).
Arguments ROk {A} _.
Arguments RFail {A} _.

Global Instance r_outcome_eq_dec {A} `{EqDecision A} : EqDecision (r_outcome A).
Proof. solve_decision. Defined.

Inductive poly_cutoff (V Stamp : Type) :=
  | PolyStamp (stamp_of : V -> Stamp)
  | PolyComparer (eq_V : V -> V -> bool).
Arguments PolyStamp {V Stamp} _.
Arguments PolyComparer {V Stamp} _.

Inductive dag_payload (V Stamp : Type) :=
  | DPNonValue (err : Z)
  | DPResident (v : V) (ms : option Stamp)
  | DPEvicted (ms : option Stamp).
Arguments DPNonValue {V Stamp} _.
Arguments DPResident {V Stamp} _ _.
Arguments DPEvicted {V Stamp} _.

Inductive dag_action (SigId K SVal : Type) :=
  | ActWrite (sig : SigId) (sv : SVal)
  | ActGet (k : K)
  | ActFlush
  | ActEvictPayload (k : K)
  | ActRetireKey (k : K).
Arguments ActWrite {SigId K SVal} _ _.
Arguments ActGet {SigId K SVal} _.
Arguments ActFlush {SigId K SVal}.
Arguments ActEvictPayload {SigId K SVal} _.
Arguments ActRetireKey {SigId K SVal} _.

Record dag_slot (SigId EffId V Stamp : Type) `{Countable EffId} := {
  ds_fresh : freshness;
  ds_payload : dag_payload V Stamp;
  ds_deps : list SigId;
  ds_observers : gset EffId;
  ds_pins : nat
}.
Arguments Build_dag_slot {SigId EffId V Stamp _ _} _ _ _ _ _.
Arguments ds_fresh {SigId EffId V Stamp _ _} _.
Arguments ds_payload {SigId EffId V Stamp _ _} _.
Arguments ds_deps {SigId EffId V Stamp _ _} _.
Arguments ds_observers {SigId EffId V Stamp _ _} _.
Arguments ds_pins {SigId EffId V Stamp _ _} _.

Record dag_effect (SigId K Out : Type) := {
  ef_fresh : freshness;
  ef_keys : list K;
  ef_sigs : list SigId;
  ef_runs : nat;
  ef_settled : option Out
}.
Arguments Build_dag_effect {SigId K Out} _ _ _ _ _.
Arguments ef_fresh {SigId K Out} _.
Arguments ef_keys {SigId K Out} _.
Arguments ef_sigs {SigId K Out} _.
Arguments ef_runs {SigId K Out} _.
Arguments ef_settled {SigId K Out} _.

Record dag_state (SigId K EffId SVal V Stamp Out : Type)
    `{Countable SigId, Countable K, Countable EffId} := {
  dg_sigs : gmap SigId SVal;
  dg_slots : gmap K (dag_slot SigId EffId V Stamp);
  dg_effects : gmap EffId (dag_effect SigId K Out)
}.
Arguments Build_dag_state {SigId K EffId SVal V Stamp Out _ _ _ _ _ _} _ _ _.
Arguments dg_sigs {SigId K EffId SVal V Stamp Out _ _ _ _ _ _} _.
Arguments dg_slots {SigId K EffId SVal V Stamp Out _ _ _ _ _ _} _.
Arguments dg_effects {SigId K EffId SVal V Stamp Out _ _ _ _ _ _} _.

Section ReactiveFamilySimulation.
  Context {SigId K EffId SVal V Stamp Out : Type}.
  Context `{Countable SigId, Countable K, Countable EffId, EqDecision SVal, EqDecision Stamp, EqDecision Out}.

  Local Notation dslot := (dag_slot SigId EffId V Stamp).
  Local Notation deff := (dag_effect SigId K Out).
  Local Notation dstate := (dag_state SigId K EffId SVal V Stamp Out).
  Local Notation dact := (dag_action SigId K SVal).

  Variable obs_eq : V -> V -> Prop.
  Context `{!Equivalence obs_eq}.

  Definition outcome_obs_eq (o1 o2 : r_outcome V) : Prop :=
    match o1, o2 with
    | ROk v1, ROk v2 => obs_eq v1 v2
    | RFail e1, RFail e2 => e1 = e2
    | _, _ => False
    end.

  Global Instance outcome_obs_eq_equiv : Equivalence outcome_obs_eq.
  Proof.
    split.
    - intros [v|e]; simpl; reflexivity.
    - intros [v1|e1] [v2|e2]; simpl; auto. intros Hsym. by symmetry.
    - intros [v1|e1] [v2|e2] [v3|e3]; simpl; try tauto.
      + intros H12 H23. by etransitivity.
      + intros -> ->. reflexivity.
  Qed.

  Fixpoint list_outcome_obs_eq (l1 l2 : list (r_outcome V)) : Prop :=
    match l1, l2 with
    | [], [] => True
    | x :: xs, y :: ys => outcome_obs_eq x y /\ list_outcome_obs_eq xs ys
    | _, _ => False
    end.

  Variable rule_eval : gmap SigId SVal -> K -> r_outcome V * list SigId.

  Hypothesis rule_frame :
    forall sigs1 sigs2 k,
      (forall sig, sig ∈ (rule_eval sigs1 k).2 -> sigs1 !! sig = sigs2 !! sig) ->
      outcome_obs_eq (rule_eval sigs1 k).1 (rule_eval sigs2 k).1 /\
      (rule_eval sigs1 k).2 = (rule_eval sigs2 k).2.

  Variable all_effects : list EffId.

  Variable eff_eval : EffId -> gmap SigId SVal -> (K -> r_outcome V) -> Out * list K * list SigId.

  Hypothesis eff_congruent :
    forall eid sigs1 sigs2 rd1 rd2,
      let '(out1, ks1, ss1) := eff_eval eid sigs1 rd1 in
      (forall sig, sig ∈ ss1 -> sigs1 !! sig = sigs2 !! sig) ->
      (forall k, k ∈ ks1 -> outcome_obs_eq (rd1 k) (rd2 k)) ->
      eff_eval eid sigs1 rd1 = eff_eval eid sigs2 rd2.

  Definition mark_eff_check (ef : deff) : deff :=
    match ef_fresh ef with
    | Clean => {| ef_fresh := Check; ef_keys := ef_keys ef; ef_sigs := ef_sigs ef;
                  ef_runs := ef_runs ef; ef_settled := ef_settled ef |}
    | _ => ef
    end.

  Definition mark_eff_dirty (ef : deff) : deff :=
    {| ef_fresh := Dirty; ef_keys := ef_keys ef; ef_sigs := ef_sigs ef;
       ef_runs := ef_runs ef; ef_settled := ef_settled ef |}.

  Definition map_effects_in (obs : gset EffId) (f : deff -> deff) (effs : gmap EffId deff) : gmap EffId deff :=
    map_imap (fun eid ef => Some (if decide (eid ∈ obs) then f ef else ef)) effs.

  Definition fresh_payload_of (cm : poly_cutoff V Stamp) (res : r_outcome V) : dag_payload V Stamp :=
    match res with
    | RFail err => DPNonValue err
    | ROk v =>
      match cm with
      | PolyStamp stamp_of => DPResident v (Some (stamp_of v))
      | PolyComparer _ => DPResident v None
      end
    end.

  Definition poly_recompute_payload (cm : poly_cutoff V Stamp) (prev : dag_payload V Stamp) (res : r_outcome V)
      : bool * dag_payload V Stamp :=
    match res with
    | RFail err =>
      let moved := match prev with DPNonValue err0 => bool_decide (err <> err0) | _ => true end in
      (moved, DPNonValue err)
    | ROk v =>
      match cm with
      | PolyStamp stamp_of =>
        let st := stamp_of v in
        let moved :=
          match prev with
          | DPResident _ (Some st0) | DPEvicted (Some st0) => bool_decide (st <> st0)
          | _ => true
          end in
        (moved, DPResident v (Some st))
      | PolyComparer eq_V =>
        let moved :=
          match prev with
          | DPResident v0 _ => negb (eq_V v0 v)
          | _ => true
          end in
        (moved, DPResident v None)
      end
    end.

  Definition dag_ensure_current (cm : poly_cutoff V Stamp) (k : K) (st : dstate) : dstate :=
    match dg_slots st !! k with
    | None =>
      let '(res, deps) := rule_eval (dg_sigs st) k in
      let sl := {| ds_fresh := Clean; ds_payload := fresh_payload_of cm res;
                   ds_deps := deps; ds_observers := ∅; ds_pins := 0 |} in
      {| dg_sigs := dg_sigs st; dg_slots := <[k := sl]> (dg_slots st); dg_effects := dg_effects st |}
    | Some sl =>
      if decide (ds_fresh sl = Clean) then st
      else
        let '(res, deps) := rule_eval (dg_sigs st) k in
        let '(moved, next_p) := poly_recompute_payload cm (ds_payload sl) res in
        let sl' := {| ds_fresh := Clean; ds_payload := next_p; ds_deps := deps;
                      ds_observers := ds_observers sl; ds_pins := ds_pins sl |} in
        let effs' := if moved then map_effects_in (ds_observers sl) mark_eff_dirty (dg_effects st)
                     else dg_effects st in
        {| dg_sigs := dg_sigs st; dg_slots := <[k := sl']> (dg_slots st); dg_effects := effs' |}
    end.

  Definition dag_get_key (cm : poly_cutoff V Stamp) (k : K) (st : dstate) : dstate * r_outcome V :=
    let st1 := dag_ensure_current cm k st in
    match dg_slots st1 !! k with
    | None =>
      let '(res, _) := rule_eval (dg_sigs st1) k in (st1, res)
    | Some sl =>
      match ds_payload sl with
      | DPResident v _ => (st1, ROk v)
      | DPNonValue err => (st1, RFail err)
      | DPEvicted _ =>
        let '(res, deps) := rule_eval (dg_sigs st1) k in
        let sl' := {| ds_fresh := Clean; ds_payload := fresh_payload_of cm res;
                      ds_deps := deps; ds_observers := ds_observers sl; ds_pins := ds_pins sl |} in
        ({| dg_sigs := dg_sigs st1; dg_slots := <[k := sl']> (dg_slots st1); dg_effects := dg_effects st1 |}, res)
      end
    end.

  Definition attach_eff_to_keys (cm : poly_cutoff V Stamp) (eid : EffId) (ks : list K) (st : dstate) : dstate :=
    foldl (fun acc k =>
      let '(acc1, _) := dag_get_key cm k acc in
      match dg_slots acc1 !! k with
      | None => acc1
      | Some sl =>
        let sl' := {| ds_fresh := ds_fresh sl; ds_payload := ds_payload sl; ds_deps := ds_deps sl;
                      ds_observers := {[eid]} ∪ ds_observers sl; ds_pins := ds_pins sl |} in
        {| dg_sigs := dg_sigs acc1; dg_slots := <[k := sl']> (dg_slots acc1); dg_effects := dg_effects acc1 |}
      end) st ks.

  Definition detach_eff_from_all (eid : EffId) (slots : gmap K dslot) : gmap K dslot :=
    (fun sl => {| ds_fresh := ds_fresh sl; ds_payload := ds_payload sl; ds_deps := ds_deps sl;
                  ds_observers := ds_observers sl ∖ {[eid]}; ds_pins := ds_pins sl |}) <$> slots.

  Definition run_one_effect (cm : poly_cutoff V Stamp) (eid : EffId) (st : dstate) : dstate :=
    match dg_effects st !! eid with
    | None => st
    | Some ef =>
      let st_chk :=
        if decide (ef_fresh ef = Check) then
          let s_walk := foldl (fun acc k => dag_ensure_current cm k acc) st (ef_keys ef) in
          match dg_effects s_walk !! eid with
          | Some ef' =>
            if decide (ef_fresh ef' = Check) then
              let ef_cl := {| ef_fresh := Clean; ef_keys := ef_keys ef'; ef_sigs := ef_sigs ef';
                              ef_runs := ef_runs ef'; ef_settled := ef_settled ef' |} in
              {| dg_sigs := dg_sigs s_walk; dg_slots := dg_slots s_walk;
                 dg_effects := <[eid := ef_cl]> (dg_effects s_walk) |}
            else s_walk
          | None => s_walk
          end
        else st in
      match dg_effects st_chk !! eid with
      | None => st_chk
      | Some ef1 =>
        if decide (ef_fresh ef1 = Dirty) then
          let st_det := {| dg_sigs := dg_sigs st_chk;
                           dg_slots := detach_eff_from_all eid (dg_slots st_chk);
                           dg_effects := dg_effects st_chk |} in
          let '(out, ks, ss) := eff_eval eid (dg_sigs st_det) (fun k => (dag_get_key cm k st_det).2) in
          let st_att := attach_eff_to_keys cm eid ks st_det in
          let ef_done := {| ef_fresh := Clean; ef_keys := ks; ef_sigs := ss;
                            ef_runs := S (ef_runs ef1); ef_settled := Some out |} in
          {| dg_sigs := dg_sigs st_att; dg_slots := dg_slots st_att;
             dg_effects := <[eid := ef_done]> (dg_effects st_att) |}
        else st_chk
      end
    end.

  Definition dag_flush (cm : poly_cutoff V Stamp) (st : dstate) : dstate :=
    foldl (fun acc eid => run_one_effect cm eid acc) st all_effects.

  Definition dag_write (sig : SigId) (sv : SVal) (st : dstate) : dstate :=
    if decide (dg_sigs st !! sig = Some sv) then st
    else
      let sigs' := <[sig := sv]> (dg_sigs st) in
      let slots' :=
        (fun sl =>
           if bool_decide (sig ∈ ds_deps sl) then
             {| ds_fresh := Dirty; ds_payload := ds_payload sl; ds_deps := ds_deps sl;
                ds_observers := ds_observers sl; ds_pins := ds_pins sl |}
           else sl) <$> dg_slots st in
      let check_effs : gset EffId :=
        foldr (fun p acc => if bool_decide (sig ∈ ds_deps p.2) then ds_observers p.2 ∪ acc else acc)
          ∅ (map_to_list (dg_slots st)) in
      let effs1 := map_effects_in check_effs mark_eff_check (dg_effects st) in
      let effs2 :=
        (fun ef => if bool_decide (sig ∈ ef_sigs ef) then mark_eff_dirty ef else ef) <$> effs1 in
      {| dg_sigs := sigs'; dg_slots := slots'; dg_effects := effs2 |}.

  Definition dag_step (cm : poly_cutoff V Stamp) (evict_enabled : bool) (act : dact) (st : dstate)
      : dstate * option (r_outcome V) :=
    match act with
    | ActWrite sig sv => (dag_write sig sv st, None)
    | ActGet k =>
      let '(st', res) := dag_get_key cm k st in
      (st', Some res)
    | ActFlush => (dag_flush cm st, None)
    | ActEvictPayload k =>
      if negb evict_enabled then (st, None)
      else
        match dg_slots st !! k with
        | Some sl =>
          if bool_decide (ds_pins sl = 0) then
            let next_p :=
              match ds_payload sl with
              | DPResident _ ms => DPEvicted ms
              | p => p
              end in
            let sl' := {| ds_fresh := ds_fresh sl; ds_payload := next_p; ds_deps := ds_deps sl;
                          ds_observers := ds_observers sl; ds_pins := ds_pins sl |} in
            ({| dg_sigs := dg_sigs st; dg_slots := <[k := sl']> (dg_slots st); dg_effects := dg_effects st |}, None)
          else (st, None)
        | None => (st, None)
        end
    | ActRetireKey k =>
      if negb evict_enabled then (st, None)
      else
        match dg_slots st !! k with
        | Some sl =>
          if bool_decide (ds_pins sl = 0) && bool_decide (ds_observers sl = ∅) then
            ({| dg_sigs := dg_sigs st; dg_slots := delete k (dg_slots st); dg_effects := dg_effects st |}, None)
          else (st, None)
        | None => (st, None)
        end
    end.

  Fixpoint dag_run_fueled (fuel : nat) (cm : poly_cutoff V Stamp) (evict_enabled : bool)
      (tr : list dact) (st : dstate) : option (dstate * list (r_outcome V)) :=
    match tr with
    | [] => Some (st, [])
    | act :: rest =>
      match fuel with
      | 0 => None
      | S f =>
        let '(st1, mres) := dag_step cm evict_enabled act st in
        match dag_run_fueled f cm evict_enabled rest st1 with
        | None => None
        | Some (st2, outs) =>
          Some (st2, match mres with Some r => r :: outs | None => outs end)
        end
      end
    end.

  Definition init_dag_state (sigs0 : gmap SigId SVal) : dstate :=
    let effs0 :=
      foldr (fun eid acc =>
               <[eid := {| ef_fresh := Dirty; ef_keys := []; ef_sigs := [];
                           ef_runs := 0; ef_settled := None |}]> acc)
        ∅ all_effects in
    {| dg_sigs := sigs0; dg_slots := ∅; dg_effects := effs0 |}.

  Definition cutoff_sound (cm : poly_cutoff V Stamp) : Prop :=
    match cm with
    | PolyStamp f => forall v1 v2, obs_eq v1 v2 <-> f v1 = f v2
    | PolyComparer eqv => forall v1 v2, obs_eq v1 v2 <-> eqv v1 v2 = true
    end.

  Definition payload_agrees (cm : poly_cutoff V Stamp) (p : dag_payload V Stamp) (ref_o : r_outcome V) : Prop :=
    match p, ref_o, cm with
    | DPNonValue err, RFail err0, _ => err = err0
    | DPResident v (Some st), ROk v0, PolyStamp f => obs_eq v v0 /\ st = f v /\ st = f v0
    | DPResident v None, ROk v0, PolyComparer _ => obs_eq v v0
    | DPEvicted (Some st), ROk v0, PolyStamp f => st = f v0
    | DPEvicted None, ROk _, PolyComparer _ => True
    | _, _, _ => False
    end.

  Definition slot_tracks_last (cm : poly_cutoff V Stamp) (sigs : gmap SigId SVal)
      (k : K) (sl : dslot) (last_r : r_outcome V) : Prop :=
    (ds_fresh sl = Clean -> outcome_obs_eq (rule_eval sigs k).1 last_r) /\
    (forall res_new,
       (poly_recompute_payload cm (ds_payload sl) res_new).1 = false ->
       outcome_obs_eq res_new last_r).

  Record dag_inv (cm : poly_cutoff V Stamp) (st : dstate) : Prop := {
    dgi_clean_slot :
      forall k sl, dg_slots st !! k = Some sl -> ds_fresh sl = Clean ->
        ds_deps sl = (rule_eval (dg_sigs st) k).2 /\
        payload_agrees cm (ds_payload sl) (rule_eval (dg_sigs st) k).1;
    dgi_obs_sym :
      forall k sl eid, dg_slots st !! k = Some sl -> eid ∈ ds_observers sl ->
        exists ef, dg_effects st !! eid = Some ef /\ (ef_fresh ef <> Dirty -> k ∈ ef_keys ef);
    dgi_eff :
      forall eid ef, dg_effects st !! eid = Some ef -> ef_fresh ef <> Dirty ->
        exists sigs_last rd_last out0,
          eff_eval eid sigs_last rd_last = (out0, ef_keys ef, ef_sigs ef) /\
          ef_settled ef = Some out0 /\
          (forall sig, sig ∈ ef_sigs ef -> dg_sigs st !! sig = sigs_last !! sig) /\
          (forall k, k ∈ ef_keys ef ->
             exists sl,
               dg_slots st !! k = Some sl /\
               eid ∈ ds_observers sl /\
               slot_tracks_last cm (dg_sigs st) k sl (rd_last k) /\
               (ef_fresh ef = Clean -> ds_fresh sl = Clean))
  }.

  Lemma fresh_payload_agrees cm res :
    payload_agrees cm (fresh_payload_of cm res) res.
  Proof.
    destruct res as [v|err]; simpl; [|reflexivity].
    destruct cm as [f|eqv]; simpl; [split_and!; reflexivity | reflexivity].
  Qed.

  Lemma fresh_payload_tracks_last cm sigs k deps obs pins res last_r :
    cutoff_sound cm ->
    res = (rule_eval sigs k).1 ->
    outcome_obs_eq res last_r ->
    slot_tracks_last cm sigs k
      {| ds_fresh := Clean; ds_payload := fresh_payload_of cm res;
         ds_deps := deps; ds_observers := obs; ds_pins := pins |} last_r.
  Proof.
    intros Hcs -> Heq. split; simpl.
    - intros _. exact Heq.
    - intros res_new Hmv.
      assert (Heq_new : outcome_obs_eq res_new (rule_eval sigs k).1).
      { destruct cm as [f|eqv], ((rule_eval sigs k).1) as [v0|err0], res_new as [v1|err1];
          simpl in Hcs, Hmv; try discriminate.
        - apply bool_decide_eq_false in Hmv.
          assert (f v1 = f v0) by (destruct (decide (f v1 = f v0)); [assumption | contradiction]).
          by apply Hcs.
        - apply bool_decide_eq_false in Hmv. simpl.
          destruct (decide (err1 = err0)); [assumption | contradiction].
        - apply negb_false_iff in Hmv. apply Hcs in Hmv. by symmetry.
        - apply bool_decide_eq_false in Hmv. simpl.
          destruct (decide (err1 = err0)); [assumption | contradiction]. }
      by etransitivity.
  Qed.

  Lemma payload_agrees_tracks_self cm sigs k sl :
    cutoff_sound cm ->
    ds_fresh sl = Clean ->
    payload_agrees cm (ds_payload sl) (rule_eval sigs k).1 ->
    slot_tracks_last cm sigs k sl (rule_eval sigs k).1.
  Proof.
    intros Hcs Hcl Hpa. split.
    - intros _. reflexivity.
    - intros res_new Hmv.
      destruct cm as [f|eqv], (ds_payload sl) as [e0|vr [st|]|[st|]],
               ((rule_eval sigs k).1) as [v0|err0], res_new as [v1|err1];
        simpl in Hcs, Hpa, Hmv; try contradiction; try discriminate.
      + apply bool_decide_eq_false in Hmv. simpl.
        destruct (decide (err1 = e0)); [congruence | contradiction].
      + apply bool_decide_eq_false in Hmv. destruct Hpa as (_ & _ & Hst).
        assert (f v1 = st) by (destruct (decide (f v1 = st)); [assumption | contradiction]).
        assert (f v1 = f v0) by congruence. by apply Hcs.
      + apply bool_decide_eq_false in Hmv.
        assert (f v1 = st) by (destruct (decide (f v1 = st)); [assumption | contradiction]).
        assert (f v1 = f v0) by congruence. by apply Hcs.
      + apply bool_decide_eq_false in Hmv. simpl.
        destruct (decide (err1 = e0)); [congruence | contradiction].
      + apply negb_false_iff in Hmv. apply Hcs in Hmv.
        symmetry in Hmv. simpl. by etransitivity.
  Qed.

  Lemma lookup_map_effects_in obs f0 effs eid :
    map_effects_in obs f0 effs !! eid =
      (fun ef => if decide (eid ∈ obs) then f0 ef else ef) <$> (effs !! eid).
  Proof.
    unfold map_effects_in. rewrite map_lookup_imap.
    destruct (effs !! eid); reflexivity.
  Qed.

  Lemma init_effs_lookup (sigs0 : gmap SigId SVal) eid ef :
    dg_effects (init_dag_state sigs0) !! eid = Some ef ->
    eid ∈ all_effects /\ ef_fresh ef = Dirty.
  Proof.
    unfold init_dag_state; simpl.
    induction all_effects as [|e0 rest IH]; simpl.
    - rewrite lookup_empty. discriminate.
    - rewrite lookup_insert_Some. intros [[<- <-]|[Hne Hlk]].
      + split; [left|reflexivity].
      + destruct (IH Hlk) as [Hin Hfr]. split; [by right|exact Hfr].
  Qed.

  Lemma dag_inv_init cm sigs0 :
    dag_inv cm (init_dag_state sigs0).
  Proof.
    split.
    - intros k sl Hlk. simpl in Hlk. rewrite lookup_empty in Hlk. discriminate.
    - intros k sl eid Hlk. simpl in Hlk. rewrite lookup_empty in Hlk. discriminate.
    - intros eid ef Hlk Hnd.
      destruct (init_effs_lookup sigs0 eid ef Hlk) as [_ Hfr]. congruence.
  Qed.

  Lemma recompute_false_eq_fresh cm p res next_p :
    poly_recompute_payload cm p res = (false, next_p) ->
    next_p = fresh_payload_of cm res.
  Proof.
    intros Hrec. destruct res as [v|err]; simpl in Hrec.
    - destruct cm as [f|eqv]; destruct p as [e0|v0 [s0|]|[s0|]]; simplify_eq/=; reflexivity.
    - destruct p; simplify_eq/=; reflexivity.
  Qed.

  Lemma dag_ensure_current_inv cm k st :
    cutoff_sound cm ->
    dag_inv cm st ->
    dag_inv cm (dag_ensure_current cm k st) /\
    dg_sigs (dag_ensure_current cm k st) = dg_sigs st /\
    (forall eid, dg_effects st !! eid = None -> dg_effects (dag_ensure_current cm k st) !! eid = None) /\
    (forall eid ef, dg_effects st !! eid = Some ef ->
       exists ef', dg_effects (dag_ensure_current cm k st) !! eid = Some ef' /\
                   ef_runs ef' = ef_runs ef /\
                   ef_settled ef' = ef_settled ef /\
                   ef_keys ef' = ef_keys ef /\
                   ef_sigs ef' = ef_sigs ef /\
                   (ef_fresh ef = Clean -> ef_fresh ef' = Clean) /\
                   (ef_fresh ef = Dirty -> ef_fresh ef' = Dirty)) /\
    (forall k' sl, dg_slots st !! k' = Some sl -> ds_fresh sl = Clean ->
       dg_slots (dag_ensure_current cm k st) !! k' = Some sl) /\
    (exists sl',
       dg_slots (dag_ensure_current cm k st) !! k = Some sl' /\
       ds_fresh sl' = Clean /\
       payload_agrees cm (ds_payload sl') (rule_eval (dg_sigs st) k).1).
  Proof.
    intros Hcs Hinv.
    unfold dag_ensure_current.
    destruct (dg_slots st !! k) as [sl|] eqn:Esl.
    - destruct (decide (ds_fresh sl = Clean)) as [Hcl|Hst].
      + pose proof (dgi_clean_slot cm st Hinv k sl Esl Hcl) as [_ Hpa].
        split_and!; [exact Hinv | reflexivity | auto | | auto | exists sl; split_and!; assumption].
        intros eid ef Hef. exists ef. split_and!; auto.
      + destruct (rule_eval (dg_sigs st) k) as [res deps] eqn:Ere.
        destruct (poly_recompute_payload cm (ds_payload sl) res) as [moved next_p] eqn:Ep.
        assert (Hpa_next : payload_agrees cm next_p res).
        { unfold poly_recompute_payload in Ep.
          destruct res as [v|err]; [destruct cm; simplify_eq/=; [split_and!; reflexivity | reflexivity]
                                   | simplify_eq/=; reflexivity]. }
        split_and!; [|reflexivity| | | |].
        * split; simpl.
          -- intros k' sl' Hk' Hcl'. rewrite lookup_insert_Some in Hk'.
             destruct Hk' as [[<- <-]|[Hne Hk']].
             ++ rewrite Ere; simpl. split; [reflexivity|exact Hpa_next].
             ++ exact (dgi_clean_slot cm st Hinv k' sl' Hk' Hcl').
          -- intros k' sl' eid Hk' Hobs'. rewrite lookup_insert_Some in Hk'.
             destruct Hk' as [[<- <-]|[Hne Hk']]; simpl in Hobs'.
             ++ destruct (dgi_obs_sym cm st Hinv k sl eid Esl Hobs') as (ef0 & Hef0 & Himp0).
                destruct moved.
                ** rewrite lookup_map_effects_in, Hef0; simpl; rewrite decide_True by exact Hobs'.
                   eexists. split; [reflexivity | intros Hbad; simpl in Hbad; congruence].
                ** exists ef0. split; [exact Hef0 | exact Himp0].
             ++ destruct (dgi_obs_sym cm st Hinv k' sl' eid Hk' Hobs') as (ef0 & Hef0 & Himp0).
                destruct moved; [|exists ef0; split; assumption].
                rewrite lookup_map_effects_in, Hef0; simpl.
                destruct (decide (eid ∈ ds_observers sl)).
                ** eexists. split; [reflexivity | intros Hbad; simpl in Hbad; congruence].
                ** exists ef0. split; [reflexivity | exact Himp0].
          -- intros eid ef Hef Hnd.
             assert (Hef0_obs : dg_effects st !! eid = Some ef /\ (moved = true -> eid ∉ ds_observers sl)).
             { destruct moved; [|split; [exact Hef | intros; discriminate]].
               rewrite lookup_map_effects_in in Hef.
               destruct (dg_effects st !! eid) as [ef0|]; simpl in Hef; [|discriminate].
               injection Hef as <-.
               destruct (decide (eid ∈ ds_observers sl)) as [Hin|Hnin]; [simpl in Hnd; congruence|].
               split; [reflexivity|intros _; exact Hnin]. }
             destruct Hef0_obs as [Hef0 Hnot_moved_obs].
             destruct (dgi_eff cm st Hinv eid ef Hef0 Hnd)
               as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs & Hkeys).
             exists sigs_last, rd_last, out0.
             split_and!; [exact Heval | exact Hset | exact Hsigs |].
             intros k' Hink'.
             destruct (Hkeys k' Hink') as (sl0 & Hsl0 & Hobs0 & Htrk0 & Hcl_imp).
             destruct (decide (k = k')) as [<-|Hne].
             ++ rewrite Esl in Hsl0. injection Hsl0 as <-.
                destruct moved eqn:Emv.
                ** exfalso. exact (Hnot_moved_obs eq_refl Hobs0).
                ** pose proof (proj2 Htrk0 res ltac:(rewrite Ep; reflexivity)) as Heq_last.
                   pose proof (recompute_false_eq_fresh cm (ds_payload sl) res next_p Ep) as ->.
                   rewrite lookup_insert_eq.
                   eexists. split_and!; [reflexivity | exact Hobs0 | | intros _; reflexivity].
                   apply fresh_payload_tracks_last; [exact Hcs | rewrite Ere; reflexivity | exact Heq_last].
             ++ rewrite lookup_insert_ne; [|exact Hne].
                exists sl0. split_and!; assumption.
        * intros eid Hnone. simpl. destruct moved; [|exact Hnone].
          rewrite lookup_map_effects_in, Hnone. reflexivity.
        * intros eid ef Hef. simpl. destruct moved.
          -- rewrite lookup_map_effects_in, Hef; simpl.
             destruct (decide (eid ∈ ds_observers sl)) as [Hin_obs|Hnin].
             ++ eexists. split_and!; try reflexivity.
                intros Hcl_ef. exfalso.
                destruct (dgi_obs_sym cm st Hinv k sl eid Esl Hin_obs) as (ef0 & Hef0 & Himp0).
                rewrite Hef in Hef0. injection Hef0 as <-.
                assert (Hink : k ∈ ef_keys ef) by (apply Himp0; congruence).
                destruct (dgi_eff cm st Hinv eid ef Hef ltac:(congruence))
                  as (sigs_l & rd_l & out_l & _ & _ & _ & Hkeys).
                destruct (Hkeys k Hink) as (sl0 & Hsl0 & _ & _ & Hcl_sl).
                rewrite Esl in Hsl0. injection Hsl0 as <-.
                exact (Hst (Hcl_sl Hcl_ef)).
             ++ exists ef. split_and!; auto.
          -- exists ef. split_and!; auto.
        * intros k' sl0 Hsl0 Hcl0. simpl.
          assert (Hne : k <> k') by congruence.
          by rewrite lookup_insert_ne.
        * eexists. simpl. rewrite lookup_insert_eq; simpl. split_and!; [reflexivity|reflexivity|exact Hpa_next].
    - destruct (rule_eval (dg_sigs st) k) as [res deps] eqn:Ere.
      assert (Hpa : payload_agrees cm (fresh_payload_of cm res) res) by exact (fresh_payload_agrees cm res).
      split_and!; [|reflexivity|auto| | |].
      + split; simpl.
        * intros k' sl' Hk' Hcl'. rewrite lookup_insert_Some in Hk'.
          destruct Hk' as [[<- <-]|[Hne Hk']].
          -- rewrite Ere; simpl. split; [reflexivity|exact Hpa].
          -- exact (dgi_clean_slot cm st Hinv k' sl' Hk' Hcl').
        * intros k' sl' eid Hk' Hobs'. rewrite lookup_insert_Some in Hk'.
          destruct Hk' as [[<- <-]|[Hne Hk']]; [simpl in Hobs'; set_solver | exact (dgi_obs_sym cm st Hinv k' sl' eid Hk' Hobs')].
        * intros eid ef Hef Hnd.
          destruct (dgi_eff cm st Hinv eid ef Hef Hnd)
            as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs & Hkeys).
          exists sigs_last, rd_last, out0.
          split_and!; [exact Heval|exact Hset|exact Hsigs|].
          intros k' Hink'.
          destruct (Hkeys k' Hink') as (sl0 & Hsl0 & Hobs0 & Htrk0 & Hcl_imp).
          assert (Hne : k <> k') by congruence.
          rewrite lookup_insert_ne; [|exact Hne].
          exists sl0. split_and!; assumption.
      + intros eid ef Hef. exists ef. split_and!; auto.
      + intros k' sl0 Hsl0 Hcl0. simpl. assert (Hne : k <> k') by congruence.
        by rewrite lookup_insert_ne.
      + eexists. simpl. rewrite lookup_insert_eq; simpl. split_and!; [reflexivity|reflexivity|exact Hpa].
  Qed.

  Lemma dag_get_key_inv_and_obs cm k st :
    cutoff_sound cm ->
    dag_inv cm st ->
    let '(st', res) := dag_get_key cm k st in
    dag_inv cm st' /\
    dg_sigs st' = dg_sigs st /\
    dg_effects st' = dg_effects (dag_ensure_current cm k st) /\
    outcome_obs_eq res (rule_eval (dg_sigs st) k).1 /\
    (forall k' sl, dg_slots st !! k' = Some sl -> ds_fresh sl = Clean ->
       exists sl', dg_slots st' !! k' = Some sl' /\
                   ds_fresh sl' = Clean /\
                   ds_observers sl' = ds_observers sl /\
                   payload_agrees cm (ds_payload sl') (rule_eval (dg_sigs st) k').1) /\
    (exists sl', dg_slots st' !! k = Some sl' /\ ds_fresh sl' = Clean /\
                 payload_agrees cm (ds_payload sl') (rule_eval (dg_sigs st) k).1).
  Proof.
    intros Hcs Hinv.
    destruct (dag_ensure_current_inv cm k st Hcs Hinv)
      as (Hinv1 & Hsigs1 & _ & _ & Hkeep_cl & sl1 & Hsl1 & Hcl1 & Hpa1).
    unfold dag_get_key.
    set (st1 := dag_ensure_current cm k st) in *.
    rewrite Hsl1.
    destruct (ds_payload sl1) as [err|v ms|ms] eqn:Ep1.
    - split_and!; [exact Hinv1 | exact Hsigs1 | reflexivity | | | exists sl1; rewrite Ep1; split_and!; assumption].
      + destruct ((rule_eval (dg_sigs st) k).1) as [v0|err0]; simpl in Hpa1; [contradiction | subst; simpl; reflexivity].
      + intros k' sl0 Hsl0 Hcl0. pose proof (Hkeep_cl k' sl0 Hsl0 Hcl0) as Hsl0_1.
        pose proof (dgi_clean_slot cm st Hinv k' sl0 Hsl0 Hcl0) as [_ Hpa0].
        exists sl0. split_and!; try reflexivity; assumption.
    - split_and!; [exact Hinv1 | exact Hsigs1 | reflexivity | | | exists sl1; rewrite Ep1; split_and!; assumption].
      + destruct ((rule_eval (dg_sigs st) k).1) as [v0|err0]; simpl in Hpa1.
        * destruct cm as [f|eqv]; [destruct ms; [exact (proj1 Hpa1)|contradiction]
                                   | destruct ms; [contradiction|exact Hpa1]].
        * destruct ms; simpl in Hpa1; contradiction.
      + intros k' sl0 Hsl0 Hcl0. pose proof (Hkeep_cl k' sl0 Hsl0 Hcl0) as Hsl0_1.
        pose proof (dgi_clean_slot cm st Hinv k' sl0 Hsl0 Hcl0) as [_ Hpa0].
        exists sl0. split_and!; try reflexivity; assumption.
    - rewrite Hsigs1.
      destruct (rule_eval (dg_sigs st) k) as [res deps] eqn:Ere.
      assert (Hpa_fresh : payload_agrees cm (fresh_payload_of cm res) res)
        by exact (fresh_payload_agrees cm res).
      split_and!; [| reflexivity | reflexivity | simpl; reflexivity | |].
      + split; simpl.
        * intros k' sl' Hk' Hcl'. rewrite lookup_insert_Some in Hk'.
          destruct Hk' as [[<- <-]|[Hne Hk']].
          -- rewrite Ere; simpl. split; [reflexivity|exact Hpa_fresh].
          -- rewrite <- Hsigs1. exact (dgi_clean_slot cm st1 Hinv1 k' sl' Hk' Hcl').
        * intros k' sl' eid Hk' Hobs'. rewrite lookup_insert_Some in Hk'.
          destruct Hk' as [[<- <-]|[Hne Hk']]; simpl in Hobs'.
          -- exact (dgi_obs_sym cm st1 Hinv1 k sl1 eid Hsl1 Hobs').
          -- exact (dgi_obs_sym cm st1 Hinv1 k' sl' eid Hk' Hobs').
        * intros eid ef Hef Hnd.
          destruct (dgi_eff cm st1 Hinv1 eid ef Hef Hnd)
            as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs_l & Hkeys).
          exists sigs_last, rd_last, out0.
          split_and!; [exact Heval | exact Hset | rewrite <- Hsigs1; exact Hsigs_l |].
          intros k' Hink'.
          destruct (Hkeys k' Hink') as (sl0 & Hsl0 & Hobs0 & Htrk0 & Hcl_imp).
          destruct (decide (k = k')) as [<-|Hne].
          -- rewrite Hsl1 in Hsl0. injection Hsl0 as <-.
             pose proof (proj1 Htrk0 Hcl1) as Heq_last.
             rewrite Hsigs1, Ere in Heq_last; simpl in Heq_last.
             rewrite lookup_insert_eq.
             eexists. split_and!; [reflexivity | exact Hobs0 | | intros _; reflexivity].
             apply fresh_payload_tracks_last; [exact Hcs | rewrite Ere; reflexivity | exact Heq_last].
          -- rewrite lookup_insert_ne; [|exact Hne].
             rewrite <- Hsigs1. exists sl0. split_and!; assumption.
      + intros k' sl0 Hsl0 Hcl0. simpl.
        pose proof (Hkeep_cl k' sl0 Hsl0 Hcl0) as Hsl0_1.
        destruct (decide (k = k')) as [<-|Hne].
        * rewrite Hsl1 in Hsl0_1. injection Hsl0_1 as <-.
          rewrite lookup_insert_eq, Ere; simpl.
          eexists. split_and!; [reflexivity|reflexivity|reflexivity|exact Hpa_fresh].
        * rewrite lookup_insert_ne; [|exact Hne].
          pose proof (dgi_clean_slot cm st Hinv k' sl0 Hsl0 Hcl0) as [_ Hpa0].
          exists sl0. split_and!; try reflexivity; assumption.
      + eexists. simpl. rewrite lookup_insert_eq; simpl. split_and!; [reflexivity|reflexivity|exact Hpa_fresh].
  Qed.

  Lemma detach_eff_preserves_inv cm eid ef_dirty st :
    dag_inv cm st ->
    dg_effects st !! eid = Some ef_dirty ->
    ef_fresh ef_dirty = Dirty ->
    let st_det := {| dg_sigs := dg_sigs st;
                     dg_slots := detach_eff_from_all eid (dg_slots st);
                     dg_effects := dg_effects st |} in
    dag_inv cm st_det /\
    (forall k sl, dg_slots st_det !! k = Some sl -> eid ∉ ds_observers sl).
  Proof.
    intros Hinv Hef_d Hdirty.
    split; [|intros k sl Hk; simpl in Hk; unfold detach_eff_from_all in Hk; rewrite lookup_fmap in Hk;
             destruct (dg_slots st !! k); simplify_eq/=; set_solver].
    split; simpl.
    - intros k sl Hk Hcl. unfold detach_eff_from_all in Hk.
      rewrite lookup_fmap in Hk.
      destruct (dg_slots st !! k) as [sl0|] eqn:Esl0; simpl in Hk; [|discriminate].
      injection Hk as <-. simpl in Hcl.
      exact (dgi_clean_slot cm st Hinv k sl0 Esl0 Hcl).
    - intros k sl eid' Hk Hobs'. unfold detach_eff_from_all in Hk.
      rewrite lookup_fmap in Hk.
      destruct (dg_slots st !! k) as [sl0|] eqn:Esl0; simpl in Hk; [|discriminate].
      injection Hk as <-. simpl in Hobs'.
      apply elem_of_difference in Hobs' as [Hobs0 _].
      exact (dgi_obs_sym cm st Hinv k sl0 eid' Esl0 Hobs0).
    - intros eid' ef Hef Hnd.
      assert (Hne_eid : eid' <> eid) by congruence.
      destruct (dgi_eff cm st Hinv eid' ef Hef Hnd)
        as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs & Hkeys).
      exists sigs_last, rd_last, out0.
      split_and!; [exact Heval|exact Hset|exact Hsigs|].
      intros k Hink.
      destruct (Hkeys k Hink) as (sl0 & Hsl0 & Hobs0 & Htrk0 & Hcl_imp).
      unfold detach_eff_from_all. rewrite lookup_fmap, Hsl0; simpl.
      eexists. split_and!; [reflexivity | set_solver | exact Htrk0 | exact Hcl_imp].
  Qed.

  Lemma attach_eff_to_keys_inv cm eid ef_dirty ks st :
    cutoff_sound cm ->
    dag_inv cm st ->
    dg_effects st !! eid = Some ef_dirty ->
    ef_fresh ef_dirty = Dirty ->
    let st' := attach_eff_to_keys cm eid ks st in
    dag_inv cm st' /\
    dg_sigs st' = dg_sigs st /\
    dg_effects st' !! eid = Some ef_dirty /\
    (forall eid', eid' <> eid ->
       (dg_effects st !! eid' = None -> dg_effects st' !! eid' = None) /\
       (forall ef0, dg_effects st !! eid' = Some ef0 ->
          exists ef0', dg_effects st' !! eid' = Some ef0' /\
                       ef_runs ef0' = ef_runs ef0 /\
                       ef_settled ef0' = ef_settled ef0 /\
                       (ef_fresh ef0 = Clean -> ef_fresh ef0' = Clean))) /\
    (forall k' sl0, dg_slots st !! k' = Some sl0 -> ds_fresh sl0 = Clean -> eid ∈ ds_observers sl0 ->
       exists sl', dg_slots st' !! k' = Some sl' /\
                   ds_fresh sl' = Clean /\
                   eid ∈ ds_observers sl' /\
                   payload_agrees cm (ds_payload sl') (rule_eval (dg_sigs st) k').1) /\
    (forall k, k ∈ ks ->
       exists sl', dg_slots st' !! k = Some sl' /\
                   eid ∈ ds_observers sl' /\
                   ds_fresh sl' = Clean /\
                   payload_agrees cm (ds_payload sl') (rule_eval (dg_sigs st) k).1) /\
    (forall k sl', dg_slots st' !! k = Some sl' -> eid ∈ ds_observers sl' ->
       k ∈ ks \/ (exists sl0, dg_slots st !! k = Some sl0 /\ eid ∈ ds_observers sl0)).
  Proof.
    intros Hcs. revert st.
    induction ks as [|k rest IH]; intros st Hinv Hef_d Hdirty; simpl.
    - split_and!; [exact Hinv | reflexivity | exact Hef_d | | | |].
      + intros eid' _. split; [auto | intros ef0 Hef0; exists ef0; split_and!; auto].
      + intros k' sl0 Hsl0 Hcl0 Hobs0.
        pose proof (dgi_clean_slot cm st Hinv k' sl0 Hsl0 Hcl0) as [_ Hpa0].
        exists sl0. split_and!; assumption.
      + intros k Hin. inversion Hin.
      + intros k sl' Hsl' Hobs'. right. exists sl'. split; assumption.
    - pose proof (dag_get_key_inv_and_obs cm k st Hcs Hinv) as Hget.
      destruct (dag_get_key cm k st) as [st1 res] eqn:Egk.
      destruct Hget as (Hinv1 & Hsigs1 & Heffs1 & _ & Hkeep_cl & sl1 & Hsl1 & Hcl1 & Hpa1).
      pose proof (dag_ensure_current_inv cm k st Hcs Hinv) as (_ & _ & Heff_none & Heff_some & _).
      destruct (Heff_some eid ef_dirty Hef_d) as (ef_d1 & Hef_d1 & Hr_d1 & Hs_d1 & Hk_d1 & Hsg_d1 & _ & Hd_d1).
      specialize (Hd_d1 Hdirty).
      assert (Hef_d1_eq : ef_d1 = ef_dirty) by (destruct ef_d1, ef_dirty; simpl in *; congruence).
      subst ef_d1.
      rewrite <- Heffs1 in Hef_d1.
      set (sl1_att := {| ds_fresh := ds_fresh sl1; ds_payload := ds_payload sl1; ds_deps := ds_deps sl1;
                         ds_observers := {[eid]} ∪ ds_observers sl1; ds_pins := ds_pins sl1 |}).
      set (st2 := {| dg_sigs := dg_sigs st1; dg_slots := <[k := sl1_att]> (dg_slots st1);
                     dg_effects := dg_effects st1 |}).
      rewrite Hsl1.
      assert (Hinv2 : dag_inv cm st2).
      { split; simpl.
        - intros k' sl' Hk' Hcl'. rewrite lookup_insert_Some in Hk'.
          destruct Hk' as [[<- <-]|[Hne Hk']].
          + exact (dgi_clean_slot cm st1 Hinv1 k sl1 Hsl1 Hcl1).
          + exact (dgi_clean_slot cm st1 Hinv1 k' sl' Hk' Hcl').
        - intros k' sl' eid' Hk' Hobs'. rewrite lookup_insert_Some in Hk'.
          destruct Hk' as [[<- <-]|[Hne Hk']]; simpl in Hobs'.
          + apply elem_of_union in Hobs' as [Heid|Hobs1].
            * apply elem_of_singleton in Heid as ->.
              exists ef_dirty. split; [exact Hef_d1 | intros Hbad; congruence].
            * exact (dgi_obs_sym cm st1 Hinv1 k sl1 eid' Hsl1 Hobs1).
          + exact (dgi_obs_sym cm st1 Hinv1 k' sl' eid' Hk' Hobs').
        - intros eid' ef Hef Hnd.
          destruct (dgi_eff cm st1 Hinv1 eid' ef Hef Hnd)
            as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs_l & Hkeys).
          exists sigs_last, rd_last, out0.
          split_and!; [exact Heval|exact Hset|exact Hsigs_l|].
          intros k' Hink'.
          destruct (Hkeys k' Hink') as (sl0 & Hsl0 & Hobs0 & Htrk0 & Hcl_imp).
          destruct (decide (k = k')) as [<-|Hne].
          + rewrite Hsl1 in Hsl0. injection Hsl0 as <-.
            rewrite lookup_insert_eq.
            exists sl1_att. split_and!; [reflexivity | set_solver | exact Htrk0 | exact Hcl_imp].
          + rewrite lookup_insert_ne; [exists sl0; split_and!; assumption | exact Hne]. }
      destruct (IH st2 Hinv2 Hef_d1 Hdirty)
        as (Hinv_fin & Hsigs_fin & Hef_fin & Hother_fin & Hpres_fin & Hks_fin & Hobs_fin).
      fold sl1_att st2.
      split_and!; [exact Hinv_fin | simpl in Hsigs_fin; congruence | exact Hef_fin | | | |].
      + intros eid' Hne_e.
        destruct (Hother_fin eid' Hne_e) as [Hnone2 Hsome2].
        split.
        * intros Hn0. apply Hnone2. simpl. rewrite Heffs1. exact (Heff_none eid' Hn0).
        * intros ef0 Hef0.
          destruct (Heff_some eid' ef0 Hef0) as (ef1 & Hef1 & Hr1 & Hs1 & _ & _ & Hc1 & _).
          rewrite <- Heffs1 in Hef1.
          destruct (Hsome2 ef1 Hef1) as (ef2 & Hef2 & Hr2 & Hs2 & Hc2).
          exists ef2. split_and!; [exact Hef2 | congruence | congruence | auto].
      + intros k' sl0 Hsl0 Hcl0 Hobs0.
        destruct (Hkeep_cl k' sl0 Hsl0 Hcl0) as (sl0' & Hsl0' & Hcl0' & Hob_eq & Hpa0').
        destruct (decide (k = k')) as [<-|Hne].
        * rewrite Hsl1 in Hsl0'. injection Hsl0' as <-.
          assert (Hsl2 : dg_slots st2 !! k = Some sl1_att) by (simpl; apply lookup_insert_eq).
          destruct (Hpres_fin k sl1_att Hsl2 Hcl1 ltac:(simpl; set_solver))
            as (sl_f & Hsl_f & Hcl_f & Hob_f & Hpa_f).
          simpl in Hpa_f; rewrite Hsigs1 in Hpa_f. exists sl_f. split_and!; assumption.
        * assert (Hsl2 : dg_slots st2 !! k' = Some sl0') by (simpl; by rewrite lookup_insert_ne).
          rewrite <- Hob_eq in Hobs0.
          destruct (Hpres_fin k' sl0' Hsl2 Hcl0' Hobs0)
            as (sl_f & Hsl_f & Hcl_f & Hob_f & Hpa_f).
          simpl in Hpa_f; rewrite Hsigs1 in Hpa_f. exists sl_f. split_and!; assumption.
      + intros k' Hink'. apply elem_of_cons in Hink' as [->|Hink'].
        * assert (Hsl2 : dg_slots st2 !! k = Some sl1_att) by (simpl; apply lookup_insert_eq).
          destruct (Hpres_fin k sl1_att Hsl2 Hcl1 ltac:(simpl; set_solver))
            as (sl_f & Hsl_f & Hcl_f & Hob_f & Hpa_f).
          simpl in Hpa_f; rewrite Hsigs1 in Hpa_f. exists sl_f. split_and!; assumption.
        * destruct (Hks_fin k' Hink') as (sl_f & Hsl_f & Hob_f & Hcl_f & Hpa_f).
          simpl in Hpa_f; rewrite Hsigs1 in Hpa_f. exists sl_f. split_and!; assumption.
      + intros k' sl' Hsl' Hobs'.
        destruct (Hobs_fin k' sl' Hsl' Hobs') as [Hin_r | (sl2 & Hsl2 & Hob2)].
        * left. by right.
        * simpl in Hsl2. rewrite lookup_insert_Some in Hsl2.
          destruct Hsl2 as [[<- <-]|[Hne Hsl2]].
          -- left. by left.
          -- right.
             (* If eid ∈ ds_observers sl2 in st1, eid was already in ds_observers in st because dag_get_key never adds observers! *)
             assert (Hob_st : exists sl0, dg_slots st !! k' = Some sl0 /\ eid ∈ ds_observers sl0).
             { unfold dag_get_key in Egk.
               set (st_ec := dag_ensure_current cm k st) in *.
               assert (Hob_ec : exists sl_e, dg_slots st_ec !! k' = Some sl_e /\ eid ∈ ds_observers sl_e).
               { destruct (dg_slots st_ec !! k) as [slk|] eqn:Eslk.
                 - destruct (ds_payload slk); simplify_eq/=.
                   + eauto.
                   + eauto.
                   + destruct (rule_eval (dg_sigs st_ec) k). simplify_eq/=.
                     rewrite lookup_insert_Some in Hsl2.
                     destruct Hsl2 as [[<- <-]|[_ Hsl2]]; eauto.
                 - destruct (rule_eval (dg_sigs st_ec) k). simplify_eq/=; eauto. }
               destruct Hob_ec as (sl_e & Hsl_e & Hob_e).
               unfold st_ec, dag_ensure_current in Hsl_e.
               destruct (dg_slots st !! k) as [sl_init|] eqn:Einit.
               - destruct (decide (ds_fresh sl_init = Clean)); [eauto|].
                 destruct (rule_eval (dg_sigs st) k) as [r0 d0].
                 destruct (poly_recompute_payload cm (ds_payload sl_init) r0) as [mv0 np0].
                 simpl in Hsl_e. rewrite lookup_insert_Some in Hsl_e.
                 destruct Hsl_e as [[<- <-]|[_ Hsl_e]]; simpl in Hob_e; eauto.
               - destruct (rule_eval (dg_sigs st) k) as [r0 d0]. simpl in Hsl_e.
                 rewrite lookup_insert_Some in Hsl_e.
                 destruct Hsl_e as [[<- <-]|[_ Hsl_e]]; [simpl in Hob_e; set_solver | eauto]. }
             exact Hob_st.
  Qed.

  Lemma fold_ensure_current_inv cm (ks : list K) st :
    cutoff_sound cm ->
    dag_inv cm st ->
    let s_walk := foldl (fun acc k => dag_ensure_current cm k acc) st ks in
    dag_inv cm s_walk /\
    dg_sigs s_walk = dg_sigs st /\
    (forall eid ef, dg_effects st !! eid = Some ef ->
       exists ef', dg_effects s_walk !! eid = Some ef' /\
                   ef_runs ef' = ef_runs ef /\
                   ef_settled ef' = ef_settled ef /\
                   ef_keys ef' = ef_keys ef /\
                   ef_sigs ef' = ef_sigs ef /\
                   (ef_fresh ef = Clean -> ef_fresh ef' = Clean) /\
                   (ef_fresh ef = Dirty -> ef_fresh ef' = Dirty)) /\
    (forall k, k ∈ ks ->
       exists sl', dg_slots s_walk !! k = Some sl' /\ ds_fresh sl' = Clean).
  Proof.
    intros Hcs. revert st.
    induction ks as [|k rest IH]; intros st Hinv; simpl.
    - split_and!; [exact Hinv | reflexivity | | intros k Hin; inversion Hin].
      intros eid ef Hef. exists ef. split_and!; auto.
    - destruct (dag_ensure_current_inv cm k st Hcs Hinv)
        as (Hinv1 & Hsigs1 & _ & Heff1 & Hkeep1 & sl1 & Hsl1 & Hcl1 & _).
      set (st1 := dag_ensure_current cm k st) in *.
      destruct (IH st1 Hinv1) as (Hinv2 & Hsigs2 & Heff2 & Hks2).
      set (s_walk := foldl (fun acc k0 => dag_ensure_current cm k0 acc) st1 rest) in *.
      split_and!; [exact Hinv2 | congruence | |].
      + intros eid ef Hef.
        destruct (Heff1 eid ef Hef) as (ef1 & Hef1 & Hr1 & Hs1 & Hk1 & Hsg1 & Hc1 & Hd1).
        destruct (Heff2 eid ef1 Hef1) as (ef2 & Hef2 & Hr2 & Hs2 & Hk2 & Hsg2 & Hc2 & Hd2).
        exists ef2. split_and!; [exact Hef2 | congruence | congruence | congruence | congruence | auto | auto].
      + intros k' Hink'. apply elem_of_cons in Hink' as [->|Hink']; [|exact (Hks2 k' Hink')].
        (* k is Clean in st1, and foldl of dag_ensure_current keeps Clean slots Clean! *)
        subst s_walk.
        generalize rest st1 Hinv1 sl1 Hsl1 Hcl1.
        intros rest0. induction rest0 as [|k0 r0 IHr]; intros st0 Hinv0 sl0 Hsl0 Hcl0; simpl.
        * exists sl0. split; assumption.
        * destruct (dag_ensure_current_inv cm k0 st0 Hcs Hinv0)
            as (Hinv0' & _ & _ & _ & Hkeep0 & _).
          pose proof (Hkeep0 k sl0 Hsl0 Hcl0) as Hsl0'.
          exact (IHr _ Hinv0' sl0 Hsl0' Hcl0).
  Qed.

  Lemma ensure_current_not_clean cm k st eid ef ef' :
    dg_effects st !! eid = Some ef ->
    ef_fresh ef <> Clean ->
    dg_effects (dag_ensure_current cm k st) !! eid = Some ef' ->
    ef_fresh ef' <> Clean.
  Proof.
    intros Hef Hncl Hef'. unfold dag_ensure_current in Hef'.
    destruct (rule_eval (dg_sigs st) k) as [r0 d0].
    destruct (dg_slots st !! k) as [sl|]; simpl in Hef'; [|congruence].
    destruct (decide (ds_fresh sl = Clean)); [congruence|].
    destruct (poly_recompute_payload cm (ds_payload sl) r0) as [b np0].
    simpl in Hef'. destruct b; [|congruence].
    rewrite lookup_map_effects_in, Hef in Hef'; simpl in Hef'.
    injection Hef' as <-. destruct (decide (eid ∈ ds_observers sl)); [discriminate | exact Hncl].
  Qed.

  Lemma fold_ensure_current_not_clean cm (ks : list K) st eid ef ef' :
    dg_effects st !! eid = Some ef ->
    ef_fresh ef <> Clean ->
    dg_effects (foldl (fun acc k => dag_ensure_current cm k acc) st ks) !! eid = Some ef' ->
    ef_fresh ef' <> Clean.
  Proof.
    revert st ef.
    induction ks as [|k rest IH]; intros st ef Hef Hncl Hef'; simpl in *.
    - congruence.
    - destruct (dg_effects (dag_ensure_current cm k st) !! eid) as [ef1|] eqn:Eef1.
      + exact (IH _ _ Eef1 (ensure_current_not_clean cm k st eid ef ef1 Hef Hncl Eef1) Hef').
      + exfalso. unfold dag_ensure_current in Eef1.
        destruct (rule_eval (dg_sigs st) k) as [r0 d0].
        destruct (dg_slots st !! k) as [sl|]; simpl in Eef1; [|congruence].
        destruct (decide (ds_fresh sl = Clean)); [congruence|].
        destruct (poly_recompute_payload cm (ds_payload sl) r0) as [b np0].
        simpl in Eef1. destruct b; [rewrite lookup_map_effects_in, Hef in Eef1; discriminate | congruence].
  Qed.

  Lemma slot_tracks_last_obs_eq cm sigs k sl r1 r2 :
    outcome_obs_eq r1 r2 ->
    slot_tracks_last cm sigs k sl r1 ->
    slot_tracks_last cm sigs k sl r2.
  Proof.
    intros Heq [Ha Hb]. split.
    - intros Hcl. etransitivity; [exact (Ha Hcl) | exact Heq].
    - intros res_new Hmv. etransitivity; [exact (Hb res_new Hmv) | exact Heq].
  Qed.

  Lemma run_one_effect_inv_and_clean cm eid st :
    cutoff_sound cm ->
    dag_inv cm st ->
    let st' := run_one_effect cm eid st in
    dag_inv cm st' /\
    dg_sigs st' = dg_sigs st /\
    (forall ef, dg_effects st !! eid = Some ef ->
       exists ef', dg_effects st' !! eid = Some ef' /\
                   ef_fresh ef' = Clean /\
                   ef_runs ef <= ef_runs ef' /\
                   (ef_fresh ef = Clean -> ef' = ef)) /\
    (forall eid', eid' <> eid ->
       forall ef0, dg_effects st !! eid' = Some ef0 ->
         exists ef0', dg_effects st' !! eid' = Some ef0' /\
                      ef_runs ef0' = ef_runs ef0 /\
                      ef_settled ef0' = ef_settled ef0 /\
                      (ef_fresh ef0 = Clean -> ef_fresh ef0' = Clean)).
  Proof.
    intros Hcs Hinv.
    unfold run_one_effect.
    destruct (dg_effects st !! eid) as [ef|] eqn:Eef.
    - (* Step 1: Analyze st_chk *)
      assert (Hchk_step :
        let st_chk :=
          if decide (ef_fresh ef = Check) then
            let s_walk := foldl (fun acc k => dag_ensure_current cm k acc) st (ef_keys ef) in
            match dg_effects s_walk !! eid with
            | Some ef' =>
              if decide (ef_fresh ef' = Check) then
                let ef_cl := {| ef_fresh := Clean; ef_keys := ef_keys ef'; ef_sigs := ef_sigs ef';
                                ef_runs := ef_runs ef'; ef_settled := ef_settled ef' |} in
                {| dg_sigs := dg_sigs s_walk; dg_slots := dg_slots s_walk;
                   dg_effects := <[eid := ef_cl]> (dg_effects s_walk) |}
              else s_walk
            | None => s_walk
            end
          else st in
        dag_inv cm st_chk /\
        dg_sigs st_chk = dg_sigs st /\
        (exists ef1, dg_effects st_chk !! eid = Some ef1 /\
                     (ef_fresh ef1 = Clean \/ ef_fresh ef1 = Dirty) /\
                     ef_runs ef1 = ef_runs ef /\
                     (ef_fresh ef = Clean -> ef1 = ef)) /\
        (forall eid', eid' <> eid -> forall ef0, dg_effects st !! eid' = Some ef0 ->
           exists ef0', dg_effects st_chk !! eid' = Some ef0' /\
                        ef_runs ef0' = ef_runs ef0 /\
                        ef_settled ef0' = ef_settled ef0 /\
                        (ef_fresh ef0 = Clean -> ef_fresh ef0' = Clean))).
      { cbv zeta. destruct (decide (ef_fresh ef = Check)) as [Hischk|Hnotchk].
        - destruct (fold_ensure_current_inv cm (ef_keys ef) st Hcs Hinv)
            as (Hinv_w & Hsigs_w & Heff_w & Hks_w).
          set (s_walk := foldl (fun acc k => dag_ensure_current cm k acc) st (ef_keys ef)) in *.
          destruct (Heff_w eid ef Eef) as (efw & Hefw & Hrw & Hsw & Hkw & Hsgw & _ & _).
          rewrite Hefw.
          destruct (decide (ef_fresh efw = Check)) as [Hstill_chk|Hmoved_chk].
          + set (ef_cl := {| ef_fresh := Clean; ef_keys := ef_keys efw; ef_sigs := ef_sigs efw;
                             ef_runs := ef_runs efw; ef_settled := ef_settled efw |}).
            split_and!; [| exact Hsigs_w | |].
            * split; simpl.
              -- exact (dgi_clean_slot cm s_walk Hinv_w).
              -- intros k sl eid' Hk Hobs.
                 destruct (dgi_obs_sym cm s_walk Hinv_w k sl eid' Hk Hobs) as (ef0 & Hef0 & Himp0).
                 destruct (decide (eid = eid')) as [<-|Hne].
                 ++ rewrite Hefw in Hef0. injection Hef0 as <-.
                    rewrite lookup_insert_eq. exists ef_cl.
                    split; [reflexivity | intros _; apply Himp0; congruence].
                 ++ rewrite lookup_insert_ne; [exists ef0; split; assumption | exact Hne].
              -- intros eid' ef0 Hef0 Hnd0.
                 rewrite lookup_insert_Some in Hef0.
                 destruct Hef0 as [[<- <-]|[Hne Hef0]].
                 ++ destruct (dgi_eff cm s_walk Hinv_w eid efw Hefw ltac:(congruence))
                      as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs_l & Hkeys_l).
                    exists sigs_last, rd_last, out0.
                    simpl. split_and!; [exact Heval | exact Hset | exact Hsigs_l |].
                    intros k Hink.
                    destruct (Hkeys_l k Hink) as (sl0 & Hsl0 & Hobs0 & Htrk0 & _).
                    rewrite Hkw in Hink.
                    destruct (Hks_w k Hink) as (sl0' & Hsl0' & Hcl0').
                    rewrite Hsl0 in Hsl0'. injection Hsl0' as <-.
                    exists sl0. split_and!; [exact Hsl0 | exact Hobs0 | exact Htrk0 | intros _; exact Hcl0'].
                 ++ exact (dgi_eff cm s_walk Hinv_w eid' ef0 Hef0 Hnd0).
            * exists ef_cl. simpl. rewrite lookup_insert_eq.
              split_and!; [reflexivity | left; reflexivity | exact Hrw | intros Hbad; congruence].
            * intros eid' Hne ef0 Hef0.
              destruct (Heff_w eid' ef0 Hef0) as (ef0' & Hef0' & Hr0 & Hs0 & _ & _ & Hc0 & _).
              simpl. rewrite lookup_insert_ne; [|symmetry; exact Hne].
              exists ef0'. split_and!; assumption.
          + assert (Hefw_ncl : ef_fresh efw <> Clean).
            { eapply fold_ensure_current_not_clean; [exact Eef | congruence | exact Hefw]. }
            assert (Hefw_dirty : ef_fresh efw = Dirty).
            { destruct (ef_fresh efw); congruence. }
            split_and!; [exact Hinv_w | exact Hsigs_w | |].
            * exists efw. split_and!; [exact Hefw | right; exact Hefw_dirty | exact Hrw | intros Hbad; congruence].
            * intros eid' Hne ef0 Hef0.
              destruct (Heff_w eid' ef0 Hef0) as (ef0' & Hef0' & Hr0 & Hs0 & _ & _ & Hc0 & _).
              exists ef0'. split_and!; assumption.
        - assert (Hcd : ef_fresh ef = Clean \/ ef_fresh ef = Dirty).
          { destruct (ef_fresh ef); [left; reflexivity | contradiction | right; reflexivity]. }
          split_and!; [exact Hinv | reflexivity | |].
          + exists ef. split_and!; [exact Eef | exact Hcd | reflexivity | auto].
          + intros eid' Hne ef0 Hef0. exists ef0. split_and!; auto. }
      set (st_chk :=
          if decide (ef_fresh ef = Check) then
            let s_walk := foldl (fun acc k => dag_ensure_current cm k acc) st (ef_keys ef) in
            match dg_effects s_walk !! eid with
            | Some ef' =>
              if decide (ef_fresh ef' = Check) then
                let ef_cl := {| ef_fresh := Clean; ef_keys := ef_keys ef'; ef_sigs := ef_sigs ef';
                                ef_runs := ef_runs ef'; ef_settled := ef_settled ef' |} in
                {| dg_sigs := dg_sigs s_walk; dg_slots := dg_slots s_walk;
                   dg_effects := <[eid := ef_cl]> (dg_effects s_walk) |}
              else s_walk
            | None => s_walk
            end
          else st) in *.
      cbv zeta.
      destruct Hchk_step as (Hinv_chk & Hsigs_chk & (ef1 & Hef1 & Hcd1 & Hruns1 & Hcl_eq1) & Hother_chk).
      rewrite Hef1.
      destruct (decide (ef_fresh ef1 = Dirty)) as [Hisdirty|Hnotdirty].
      + set (st_det := {| dg_sigs := dg_sigs st_chk;
                          dg_slots := detach_eff_from_all eid (dg_slots st_chk);
                          dg_effects := dg_effects st_chk |}).
        destruct (detach_eff_preserves_inv cm eid ef1 st_chk Hinv_chk Hef1 Hisdirty)
          as (Hinv_det & Hno_obs_det).
        fold st_det in Hinv_det, Hno_obs_det.
        destruct (eff_eval eid (dg_sigs st_det) (fun k => (dag_get_key cm k st_det).2))
          as [[out ks] ss] eqn:Eeval.
        set (st_att := attach_eff_to_keys cm eid ks st_det).
        destruct (attach_eff_to_keys_inv cm eid ef1 ks st_det Hcs Hinv_det Hef1 Hisdirty)
          as (Hinv_att & Hsigs_att & Hef_att & Hother_att & _ & Hks_att & Hobs_att).
        fold st_att in Hinv_att, Hsigs_att, Hef_att, Hother_att, Hks_att, Hobs_att.
        set (ef_done := {| ef_fresh := Clean; ef_keys := ks; ef_sigs := ss;
                           ef_runs := S (ef_runs ef1); ef_settled := Some out |}).
        split_and!; [| simpl in Hsigs_att |- *; congruence | |].
        * split; simpl.
          -- exact (dgi_clean_slot cm st_att Hinv_att).
          -- intros k sl eid' Hk Hobs.
             destruct (decide (eid = eid')) as [<-|Hne].
             ++ rewrite lookup_insert_eq. exists ef_done. split; [reflexivity|].
                intros _. destruct (Hobs_att k sl Hk Hobs) as [Hin_ks | (sl0 & Hsl0 & Hob0)].
                ** exact Hin_ks.
                ** exfalso. exact (Hno_obs_det k sl0 Hsl0 Hob0).
             ++ rewrite lookup_insert_ne; [exact (dgi_obs_sym cm st_att Hinv_att k sl eid' Hk Hobs) | exact Hne].
          -- intros eid' ef0 Hef0 Hnd0.
             rewrite lookup_insert_Some in Hef0.
             destruct Hef0 as [[<- <-]|[Hne Hef0]].
             ++ exists (dg_sigs st_det), (fun k => (dag_get_key cm k st_det).2), out.
                simpl. split_and!; [exact Eeval | reflexivity | intros sig _; rewrite Hsigs_att; reflexivity |].
                intros k Hink.
                destruct (Hks_att k Hink) as (sl' & Hsl' & Hob' & Hcl' & Hpa').
                exists sl'. split_and!; [exact Hsl' | exact Hob' | | intros _; exact Hcl'].
                pose proof (payload_agrees_tracks_self cm (dg_sigs st_det) k sl' Hcs Hcl' Hpa') as Htrk_self.
                rewrite <- Hsigs_att in Htrk_self.
                pose proof (dag_get_key_inv_and_obs cm k st_det Hcs Hinv_det) as Hgk_k.
                destruct (dag_get_key cm k st_det) as [st_gk res_gk] eqn:Egk_k.
                destruct Hgk_k as (_ & _ & _ & Hobs_eq_gk & _).
                eapply slot_tracks_last_obs_eq; [|exact Htrk_self].
                simpl. rewrite <- Hsigs_att in Hobs_eq_gk. symmetry. exact Hobs_eq_gk.
             ++ exact (dgi_eff cm st_att Hinv_att eid' ef0 Hef0 Hnd0).
        * intros ef_in Hef_in. injection Hef_in as <-.
          exists ef_done. simpl. rewrite lookup_insert_eq.
          split_and!; [reflexivity | reflexivity | lia | intros Hcl_ef; specialize (Hcl_eq1 Hcl_ef); subst ef1; congruence].
        * intros eid' Hne ef0 Hef0.
          destruct (Hother_chk eid' Hne ef0 Hef0) as (ef0_c & Hef0_c & Hr0_c & Hs0_c & Hcl0_c).
          destruct (Hother_att eid' Hne) as [_ Hsome_att].
          destruct (Hsome_att ef0_c Hef0_c) as (ef0_a & Hef0_a & Hr0_a & Hs0_a & Hcl0_a).
          simpl. rewrite lookup_insert_ne; [|symmetry; exact Hne].
          exists ef0_a. split_and!; [exact Hef0_a | congruence | congruence | auto].
      + assert (Hcl1 : ef_fresh ef1 = Clean) by (destruct Hcd1; [assumption | contradiction]).
        split_and!; [exact Hinv_chk | exact Hsigs_chk | | exact Hother_chk].
        intros ef_in Hef_in. injection Hef_in as <-.
        exists ef1. split_and!; [exact Hef1 | exact Hcl1 | lia | exact Hcl_eq1].
    - split_and!; [exact Hinv | reflexivity | intros ef Hbad; discriminate |].
      intros eid' _ ef0 Hef0. exists ef0. split_and!; auto.
  Qed.

  Lemma clean_effect_denotation cm eid ef st :
    dag_inv cm st ->
    dg_effects st !! eid = Some ef ->
    ef_fresh ef = Clean ->
    let '(out_den, ks_den, ss_den) :=
      eff_eval eid (dg_sigs st) (fun k => (rule_eval (dg_sigs st) k).1) in
    ef_settled ef = Some out_den /\ ef_keys ef = ks_den /\ ef_sigs ef = ss_den.
  Proof.
    intros Hinv Hef Hcl.
    destruct (dgi_eff cm st Hinv eid ef Hef ltac:(congruence))
      as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs & Hkeys).
    assert (Heq_eval :
      eff_eval eid sigs_last rd_last =
      eff_eval eid (dg_sigs st) (fun k => (rule_eval (dg_sigs st) k).1)).
    { pose proof (eff_congruent eid sigs_last (dg_sigs st) rd_last (fun k => (rule_eval (dg_sigs st) k).1)) as Hcong.
      rewrite Heval in Hcong. rewrite Heval. apply Hcong.
      - intros sig Hsig. symmetry. exact (Hsigs sig Hsig).
      - intros k Hk. destruct (Hkeys k Hk) as (sl & _ & _ & [Htrk1 _] & Hcl_sl).
        symmetry. exact (Htrk1 (Hcl_sl Hcl)). }
    rewrite <- Heq_eval, Heval.
    split_and!; [exact Hset | reflexivity | reflexivity].
  Qed.

  Lemma fold_run_effects_inv cm (l : list EffId) st :
    cutoff_sound cm ->
    dag_inv cm st ->
    let st' := foldl (fun acc eid => run_one_effect cm eid acc) st l in
    dag_inv cm st' /\
    dg_sigs st' = dg_sigs st /\
    (forall eid ef, dg_effects st !! eid = Some ef ->
       exists ef', dg_effects st' !! eid = Some ef' /\
                   ef_runs ef <= ef_runs ef' /\
                   (ef_fresh ef = Clean -> ef_fresh ef' = Clean) /\
                   (eid ∈ l -> ef_fresh ef' = Clean)).
  Proof.
    intros Hcs. revert st.
    induction l as [|e0 rest IH]; intros st Hinv; simpl.
    - split_and!; [exact Hinv | reflexivity |].
      intros eid ef Hef. exists ef.
      split_and!; [exact Hef | lia | auto | intros Hin; inversion Hin].
    - destruct (run_one_effect_inv_and_clean cm e0 st Hcs Hinv)
        as (Hinv1 & Hsigs1 & Hself1 & Hother1).
      set (st1 := run_one_effect cm e0 st) in *.
      destruct (IH st1 Hinv1) as (Hinv2 & Hsigs2 & Hall2).
      split_and!; [exact Hinv2 | congruence |].
      intros eid ef Hef.
      destruct (decide (eid = e0)) as [->|Hne].
      + destruct (Hself1 ef Hef) as (ef1 & Hef1 & Hcl1 & Hr1 & _).
        destruct (Hall2 e0 ef1 Hef1) as (ef2 & Hef2 & Hr2 & Hkp2 & _).
        exists ef2. split_and!; [exact Hef2 | lia | intros _; exact (Hkp2 Hcl1) | intros _; exact (Hkp2 Hcl1)].
      + destruct (Hother1 eid Hne ef Hef) as (ef1 & Hef1 & Hr1 & _ & Hkp1).
        destruct (Hall2 eid ef1 Hef1) as (ef2 & Hef2 & Hr2 & Hkp2 & Hin2).
        exists ef2. split_and!; [exact Hef2 | lia | auto |].
        intros Hin. apply elem_of_cons in Hin as [Heq|Hin]; [contradiction | exact (Hin2 Hin)].
  Qed.

  Lemma dag_flush_inv_and_quiescent cm st :
    cutoff_sound cm ->
    dag_inv cm st ->
    let st' := dag_flush cm st in
    dag_inv cm st' /\
    dg_sigs st' = dg_sigs st /\
    (forall eid ef, dg_effects st !! eid = Some ef ->
       exists ef', dg_effects st' !! eid = Some ef' /\
                   ef_runs ef <= ef_runs ef' /\
                   (eid ∈ all_effects ->
                      ef_fresh ef' = Clean /\
                      ef_settled ef' = Some (eff_eval eid (dg_sigs st) (fun k => (rule_eval (dg_sigs st) k).1)).1.1)).
  Proof.
    intros Hcs Hinv. unfold dag_flush.
    destruct (fold_run_effects_inv cm all_effects st Hcs Hinv)
      as (Hinv' & Hsigs' & Hall').
    set (st' := foldl (fun acc eid => run_one_effect cm eid acc) st all_effects) in *.
    split_and!; [exact Hinv' | exact Hsigs' |].
    intros eid ef Hef.
    destruct (Hall' eid ef Hef) as (ef' & Hef' & Hruns' & _ & Hcl').
    exists ef'. split_and!; [exact Hef' | exact Hruns' |].
    intros Hin. specialize (Hcl' Hin).
    pose proof (clean_effect_denotation cm eid ef' st' Hinv' Hef' Hcl') as Hden.
    rewrite Hsigs' in Hden.
    destruct (eff_eval eid (dg_sigs st) (fun k => (rule_eval (dg_sigs st) k).1)) as [[out_d ks_d] ss_d].
    destruct Hden as (Hset' & _ & _).
    split; [exact Hcl' | exact Hset'].
  Qed.

  Lemma payload_agrees_proper cm p o1 o2 :
    cutoff_sound cm ->
    payload_agrees cm p o1 ->
    outcome_obs_eq o1 o2 ->
    payload_agrees cm p o2.
  Proof.
    intros Hcs Hpa Heq.
    destruct o1 as [v1|e1], o2 as [v2|e2]; simpl in Heq; try contradiction.
    - destruct p as [e0|vr [st|]|[st|]], cm as [f|eqv]; simpl in Hcs, Hpa |- *; try contradiction.
      + destruct Hpa as (Hv & Hst1 & Hst2).
        assert (Hf : f v1 = f v2) by (by apply Hcs).
        split_and!; [by etransitivity | exact Hst1 | congruence].
      + by etransitivity.
      + assert (Hf : f v1 = f v2) by (by apply Hcs). congruence.
      + exact I.
    - subst e2. exact Hpa.
  Qed.

  Lemma elem_of_foldr_check_effs sig (l : list (K * dslot)) k sl eid :
    (k, sl) ∈ l ->
    sig ∈ ds_deps sl ->
    eid ∈ ds_observers sl ->
    eid ∈ foldr (fun p (acc : gset EffId) =>
                   if bool_decide (sig ∈ ds_deps p.2) then ds_observers p.2 ∪ acc else acc) ∅ l.
  Proof.
    intros Hin Hsig Hobs.
    induction l as [|[k0 sl0] rest IH]; simpl in *.
    - inversion Hin.
    - apply elem_of_cons in Hin as [Heq|Hin].
      + injection Heq as <- <-. simpl. rewrite bool_decide_eq_true_2 by exact Hsig. set_solver.
      + specialize (IH Hin). destruct (bool_decide (sig ∈ ds_deps sl0)); set_solver.
  Qed.

  Lemma dag_write_inv cm sig sv st :
    cutoff_sound cm ->
    dag_inv cm st ->
    dag_inv cm (dag_write sig sv st).
  Proof.
    intros Hcs Hinv. unfold dag_write.
    destruct (decide (dg_sigs st !! sig = Some sv)) as [_|Hchg]; [exact Hinv|].
    cbv zeta.
    set (sigs' := <[sig := sv]> (dg_sigs st)).
    set (check_effs :=
      foldr (fun p acc =>
               if bool_decide (sig ∈ ds_deps p.2) then ds_observers p.2 ∪ acc else acc)
        ∅ (map_to_list (dg_slots st))).
    split; simpl.
    - intros k sl' Hk' Hcl'.
      rewrite lookup_fmap in Hk'.
      destruct (dg_slots st !! k) as [sl|] eqn:Esl; simpl in Hk'; [|discriminate].
      injection Hk' as <-.
      destruct (bool_decide (sig ∈ ds_deps sl)) eqn:Esig; [simpl in Hcl'; discriminate|].
      apply bool_decide_eq_false in Esig.
      destruct (dgi_clean_slot cm st Hinv k sl Esl Hcl') as [Hdeps Hpa].
      assert (Hunch : forall s0, s0 ∈ (rule_eval (dg_sigs st) k).2 -> dg_sigs st !! s0 = sigs' !! s0).
      { intros s0 Hs0. rewrite <- Hdeps in Hs0.
        assert (s0 <> sig) by (intros ->; contradiction).
        unfold sigs'. rewrite lookup_insert_ne; [reflexivity | symmetry; assumption]. }
      destruct (rule_frame (dg_sigs st) sigs' k Hunch) as [Hobs_eq Hdeps_eq].
      split; [congruence | eapply payload_agrees_proper; [exact Hcs | exact Hpa | exact Hobs_eq]].
    - intros k sl' eid Hk' Hobs'.
      rewrite lookup_fmap in Hk'.
      destruct (dg_slots st !! k) as [sl|] eqn:Esl; simpl in Hk'; [|discriminate].
      injection Hk' as <-.
      assert (Hobs : eid ∈ ds_observers sl) by (destruct (bool_decide (sig ∈ ds_deps sl)); exact Hobs').
      destruct (dgi_obs_sym cm st Hinv k sl eid Esl Hobs) as (ef0 & Hef0 & Himp0).
      rewrite lookup_fmap, lookup_map_effects_in, Hef0; simpl.
      eexists. split; [reflexivity|].
      unfold mark_eff_dirty, mark_eff_check.
      destruct (ef_fresh ef0) eqn:Efr0; simpl;
        destruct (decide (eid ∈ check_effs)); simpl;
        destruct (bool_decide (sig ∈ ef_sigs ef0)); simpl;
        intros Hnd2; try congruence;
        exact (Himp0 ltac:(congruence)).
    - intros eid ef2 Hef2 Hnd2.
      rewrite lookup_fmap, lookup_map_effects_in in Hef2.
      destruct (dg_effects st !! eid) as [ef0|] eqn:Eef0; simpl in Hef2; [|discriminate].
      injection Hef2 as <-.
      set (ef1 := if decide (eid ∈ check_effs) then mark_eff_check ef0 else ef0) in *.
      destruct (bool_decide (sig ∈ ef_sigs ef1)) eqn:Esig_ef;
        [unfold mark_eff_dirty in Hnd2; simpl in Hnd2; congruence|].
      apply bool_decide_eq_false in Esig_ef.
      assert (Hmeta1 : ef_keys ef1 = ef_keys ef0 /\ ef_sigs ef1 = ef_sigs ef0 /\ ef_settled ef1 = ef_settled ef0).
      { unfold ef1, mark_eff_check. destruct (decide (eid ∈ check_effs)); [destruct (ef_fresh ef0)|]; auto. }
      destruct Hmeta1 as (Hk1 & Hs1 & Hset1).
      assert (Hnd0 : ef_fresh ef0 <> Dirty).
      { intros Hd0. revert Hnd2. unfold ef1, mark_eff_check.
        destruct (decide (eid ∈ check_effs)); rewrite Hd0; intros Hnd2; congruence. }
      assert (Hcl_imp : ef_fresh ef1 = Clean -> eid ∉ check_effs /\ ef_fresh ef0 = Clean).
      { unfold ef1, mark_eff_check.
        destruct (decide (eid ∈ check_effs)) as [Hin_c|Hnin_c].
        - destruct (ef_fresh ef0) eqn:Efr0; simpl; intros Hbad; congruence.
        - intros Hcl0. split; [exact Hnin_c | exact Hcl0]. }
      destruct (dgi_eff cm st Hinv eid ef0 Eef0 Hnd0)
        as (sigs_last & rd_last & out0 & Heval & Hset0 & Hsigs0 & Hkeys0).
      exists sigs_last, rd_last, out0.
      rewrite Hk1, Hs1, Hset1.
      split_and!; [exact Heval | exact Hset0 | |].
      + intros s0 Hs0. rewrite Hs1 in Esig_ef.
        assert (s0 <> sig) by (intros ->; contradiction).
        unfold sigs'. rewrite lookup_insert_ne; [exact (Hsigs0 s0 Hs0) | symmetry; assumption].
      + intros k Hink.
        destruct (Hkeys0 k Hink) as (sl & Hsl & Hobs & [Htrk1 Htrk2] & Hcl_sl).
        rewrite lookup_fmap, Hsl; simpl.
        destruct (bool_decide (sig ∈ ds_deps sl)) eqn:Esig_sl.
        * apply bool_decide_eq_true in Esig_sl.
          eexists. split_and!; [reflexivity | exact Hobs | |].
          -- split; simpl; [intros Hbad; discriminate | exact Htrk2].
          -- intros Hcl1. destruct (Hcl_imp Hcl1) as [Hnin_c _].
             exfalso. apply Hnin_c.
             eapply elem_of_foldr_check_effs; [by apply elem_of_map_to_list | exact Esig_sl | exact Hobs].
        * apply bool_decide_eq_false in Esig_sl.
          eexists. split_and!; [reflexivity | exact Hobs | |].
          -- split; [|exact Htrk2].
             intros Hcl_s.
             destruct (dgi_clean_slot cm st Hinv k sl Hsl Hcl_s) as [Hdeps_s _].
             assert (Hunch_s : forall s0, s0 ∈ (rule_eval (dg_sigs st) k).2 -> dg_sigs st !! s0 = sigs' !! s0).
             { intros s0 Hs0. rewrite <- Hdeps_s in Hs0.
               assert (s0 <> sig) by (intros ->; contradiction).
               unfold sigs'. rewrite lookup_insert_ne; [reflexivity | symmetry; assumption]. }
             destruct (rule_frame (dg_sigs st) sigs' k Hunch_s) as [Hobs_s _].
             symmetry in Hobs_s. etransitivity; [exact Hobs_s | exact (Htrk1 Hcl_s)].
          -- intros Hcl1. destruct (Hcl_imp Hcl1) as [_ Hcl0]. exact (Hcl_sl Hcl0).
  Qed.

  Lemma dag_step_inv cm evict_enabled act st :
    cutoff_sound cm ->
    dag_inv cm st ->
    let '(st', mres) := dag_step cm evict_enabled act st in
    dag_inv cm st' /\
    (forall k r, act = ActGet k -> mres = Some r -> outcome_obs_eq r (rule_eval (dg_sigs st) k).1).
  Proof.
    intros Hcs Hinv. destruct act as [sig sv | k | | k | k]; simpl.
    - split; [exact (dag_write_inv cm sig sv st Hcs Hinv) | intros; discriminate].
    - pose proof (dag_get_key_inv_and_obs cm k st Hcs Hinv) as Hgk.
      destruct (dag_get_key cm k st) as [st' res].
      destruct Hgk as (Hinv' & _ & _ & Hobs & _).
      split; [exact Hinv' | intros k0 r Hk Hr; simplify_eq/=; exact Hobs].
    - destruct (dag_flush_inv_and_quiescent cm st Hcs Hinv) as (Hinv' & _).
      split; [exact Hinv' | intros; discriminate].
    - destruct (negb evict_enabled); [split; [exact Hinv | intros; discriminate]|].
      destruct (dg_slots st !! k) as [sl|] eqn:Esl; [|split; [exact Hinv | intros; discriminate]].
      destruct (bool_decide (ds_pins sl = 0)); [|split; [exact Hinv | intros; discriminate]].
      split; [|intros; discriminate].
      split; simpl.
      + intros k' sl' Hk' Hcl'. rewrite lookup_insert_Some in Hk'.
        destruct Hk' as [[<- <-]|[Hne Hk']]; [|exact (dgi_clean_slot cm st Hinv k' sl' Hk' Hcl')].
        destruct (dgi_clean_slot cm st Hinv k sl Esl Hcl') as [Hdeps Hpa].
        split; [exact Hdeps|].
        destruct (ds_payload sl) as [e0|v ms|ms] eqn:Ep_sl; [exact Hpa | | exact Hpa].
        destruct ((rule_eval (dg_sigs st) k).1) as [v0|e0] eqn:Ero; simpl in Hpa |- *;
          [|destruct ms, cm; simpl in Hpa; contradiction].
        destruct cm as [f|eqv]; [destruct ms; [exact (proj2 (proj2 Hpa)) | contradiction]
                                | destruct ms; [contradiction | exact I]].
      + intros k' sl' eid Hk' Hobs'. rewrite lookup_insert_Some in Hk'.
        destruct Hk' as [[<- <-]|[Hne Hk']]; simpl in Hobs'.
        * exact (dgi_obs_sym cm st Hinv k sl eid Esl Hobs').
        * exact (dgi_obs_sym cm st Hinv k' sl' eid Hk' Hobs').
      + intros eid ef Hef Hnd.
        destruct (dgi_eff cm st Hinv eid ef Hef Hnd)
          as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs & Hkeys).
        exists sigs_last, rd_last, out0.
        split_and!; [exact Heval | exact Hset | exact Hsigs |].
        intros k' Hink'.
        destruct (Hkeys k' Hink') as (sl0 & Hsl0 & Hobs0 & [Htrk1 Htrk2] & Hcl_sl).
        destruct (decide (k = k')) as [<-|Hne].
        * rewrite Esl in Hsl0. injection Hsl0 as <-.
          rewrite lookup_insert_eq.
          eexists. split_and!; [reflexivity | exact Hobs0 | | exact Hcl_sl].
          split; [exact Htrk1|].
          intros res_new Hmv. simpl in Hmv.
          destruct (ds_payload sl) as [e0|v ms|ms] eqn:Ep_sl; [exact (Htrk2 res_new Hmv) | | exact (Htrk2 res_new Hmv)].
          destruct cm as [f|eqv].
          -- destruct ms as [s0|].
             ++ apply Htrk2. destruct res_new; exact Hmv.
             ++ destruct res_new; simpl in Hmv; discriminate.
          -- destruct res_new; simpl in Hmv; discriminate.
        * rewrite lookup_insert_ne; [|exact Hne].
          exists sl0. split_and!; [exact Hsl0 | exact Hobs0 | split; assumption | exact Hcl_sl].
    - destruct (negb evict_enabled); [split; [exact Hinv | intros; discriminate]|].
      destruct (dg_slots st !! k) as [sl|] eqn:Esl; [|split; [exact Hinv | intros; discriminate]].
      destruct (bool_decide (ds_pins sl = 0) && bool_decide (ds_observers sl = ∅)) eqn:Eguard;
        [|split; [exact Hinv | intros; discriminate]].
      apply andb_true_iff in Eguard as [_ Hempty].
      apply bool_decide_eq_true in Hempty.
      split; [|intros; discriminate].
      split; simpl.
      + intros k' sl' Hk' Hcl'. rewrite lookup_delete_Some in Hk'.
        destruct Hk' as [_ Hk']. exact (dgi_clean_slot cm st Hinv k' sl' Hk' Hcl').
      + intros k' sl' eid Hk' Hobs'. rewrite lookup_delete_Some in Hk'.
        destruct Hk' as [_ Hk']. exact (dgi_obs_sym cm st Hinv k' sl' eid Hk' Hobs').
      + intros eid ef Hef Hnd.
        destruct (dgi_eff cm st Hinv eid ef Hef Hnd)
          as (sigs_last & rd_last & out0 & Heval & Hset & Hsigs & Hkeys).
        exists sigs_last, rd_last, out0.
        split_and!; [exact Heval | exact Hset | exact Hsigs |].
        intros k' Hink'.
        destruct (Hkeys k' Hink') as (sl0 & Hsl0 & Hobs0 & Htrk0 & Hcl_sl).
        assert (Hne : k <> k') by (intros <-; rewrite Esl in Hsl0; injection Hsl0 as <-; set_solver).
        rewrite lookup_delete_ne; [|exact Hne].
        exists sl0. split_and!; assumption.
  Qed.

  (** ** Exact forward simulation for `PolyStamp` (`T9a`) *)

  Definition stamp_payload_rel (p1 p2 : dag_payload V Stamp) : Prop :=
    match p1, p2 with
    | DPNonValue e1, DPNonValue e2 => e1 = e2
    | DPResident _ (Some s1), DPResident _ (Some s2) => s1 = s2
    | DPEvicted (Some s1), DPResident _ (Some s2) => s1 = s2
    | DPResident _ (Some s1), DPEvicted (Some s2) => s1 = s2
    | DPEvicted (Some s1), DPEvicted (Some s2) => s1 = s2
    | _, _ => False
    end.

  Record exact_sim (st1 st2 : dstate) : Prop := {
    es_sigs : dg_sigs st1 = dg_sigs st2;
    es_effects : dg_effects st1 = dg_effects st2;
    es_slots :
      forall k,
        (dg_slots st1 !! k = None /\ forall sl2, dg_slots st2 !! k = Some sl2 -> ds_observers sl2 = ∅) \/
        (exists sl1 sl2,
           dg_slots st1 !! k = Some sl1 /\
           dg_slots st2 !! k = Some sl2 /\
           ds_fresh sl1 = ds_fresh sl2 /\
           ds_deps sl1 = ds_deps sl2 /\
           ds_observers sl1 = ds_observers sl2 /\
           stamp_payload_rel (ds_payload sl1) (ds_payload sl2))
  }.

  Lemma map_effects_in_empty f0 effs :
    map_effects_in ∅ f0 effs = effs.
  Proof.
    apply map_eq. intros eid. rewrite lookup_map_effects_in.
    destruct (effs !! eid) as [ef|]; simpl; [rewrite decide_False by set_solver; reflexivity | reflexivity].
  Qed.

  Lemma stamp_recompute_rel f p1 p2 res :
    stamp_payload_rel p1 p2 ->
    (poly_recompute_payload (PolyStamp f) p1 res).1 = (poly_recompute_payload (PolyStamp f) p2 res).1 /\
    stamp_payload_rel (poly_recompute_payload (PolyStamp f) p1 res).2
                      (poly_recompute_payload (PolyStamp f) p2 res).2.
  Proof.
    intros Hrel.
    destruct p1 as [e1|v1 [s1|]|[s1|]], p2 as [e2|v2 [s2|]|[s2|]]; simpl in Hrel; try contradiction; subst;
      destruct res as [v|err]; simpl; split; reflexivity.
  Qed.

  Lemma exact_sim_ensure_current f k st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    exact_sim st1 st2 ->
    exact_sim (dag_ensure_current (PolyStamp f) k st1)
              (dag_ensure_current (PolyStamp f) k st2).
  Proof.
    intros Hcs Hinv1 Hinv2 [Hsigs Heffs Hslots].
    unfold dag_ensure_current. rewrite Hsigs.
    destruct (Hslots k) as [[Hnone1 Hobs2] | (sl1 & sl2 & Hsl1 & Hsl2 & Hfr & Hdp & Hob & Hpr)].
    - rewrite Hnone1.
      destruct (rule_eval (dg_sigs st2) k) as [res deps] eqn:Ere.
      assert (Hrel_self : stamp_payload_rel (fresh_payload_of (PolyStamp f) res) (fresh_payload_of (PolyStamp f) res)).
      { destruct res; simpl; reflexivity. }
      destruct (dg_slots st2 !! k) as [sl2|] eqn:Esl2.
      + specialize (Hobs2 sl2 eq_refl).
        destruct (decide (ds_fresh sl2 = Clean)) as [Hcl2|Hst2].
        * destruct (dgi_clean_slot (PolyStamp f) st2 Hinv2 k sl2 Esl2 Hcl2) as [Hdp2 Hpa2].
          rewrite Ere in Hdp2, Hpa2; simpl in Hdp2, Hpa2.
          split; simpl; [reflexivity | exact Heffs |].
          intros k'. destruct (decide (k = k')) as [<-|Hne].
          -- right. rewrite lookup_insert_eq, Esl2. eexists _, _.
             split_and!; [reflexivity | reflexivity | symmetry; exact Hcl2 | symmetry; exact Hdp2 | symmetry; exact Hobs2 |].
             destruct res as [vr|er]; destruct (ds_payload sl2) as [e0|v0 [s0|]|[s0|]] eqn:Ep_sl2; simpl in Hpa2 |- *;
               try contradiction; [exact (symmetry (proj2 (proj2 Hpa2))) | exact (symmetry Hpa2) | congruence].
          -- rewrite lookup_insert_ne; [exact (Hslots k') | exact Hne].
        * destruct (poly_recompute_payload (PolyStamp f) (ds_payload sl2) res) as [moved2 next_p2] eqn:Ep2.
          rewrite Hobs2.
          assert (Heffs_eq : (if moved2 then map_effects_in ∅ mark_eff_dirty (dg_effects st2) else dg_effects st2) = dg_effects st2).
          { destruct moved2; [apply map_effects_in_empty | reflexivity]. }
          split; simpl; [reflexivity | congruence |].
          intros k'. destruct (decide (k = k')) as [<-|Hne].
          -- right. rewrite !lookup_insert_eq; simpl. eexists _, _.
             split_and!; [reflexivity | reflexivity | reflexivity | reflexivity | reflexivity |].
             destruct res as [vr|er]; simpl in Ep2; injection Ep2 as _ <-; simpl; reflexivity.
          -- rewrite !lookup_insert_ne; [exact (Hslots k') | exact Hne | exact Hne].
      + split; simpl; [reflexivity | exact Heffs |].
        intros k'. destruct (decide (k = k')) as [<-|Hne].
        * right. rewrite !lookup_insert_eq; simpl. eexists _, _.
          split_and!; [reflexivity | reflexivity | reflexivity | reflexivity | reflexivity | exact Hrel_self].
        * rewrite !lookup_insert_ne; [exact (Hslots k') | exact Hne | exact Hne].
    - rewrite Hsl1, Hsl2, Hfr.
      destruct (decide (ds_fresh sl2 = Clean)); [split; assumption|].
      destruct (rule_eval (dg_sigs st2) k) as [res deps].
      destruct (stamp_recompute_rel f (ds_payload sl1) (ds_payload sl2) res Hpr) as [Hmv_eq Hpr_next].
      destruct (poly_recompute_payload (PolyStamp f) (ds_payload sl1) res) as [mv1 np1] eqn:Ep1.
      destruct (poly_recompute_payload (PolyStamp f) (ds_payload sl2) res) as [mv2 np2] eqn:Ep2.
      simpl in Hmv_eq, Hpr_next. subst mv2.
      rewrite Hob, Heffs.
      split; simpl; [reflexivity | reflexivity |].
      intros k'. destruct (decide (k = k')) as [<-|Hne].
      + right. rewrite !lookup_insert_eq; simpl. eexists _, _.
        split_and!; [reflexivity | reflexivity | reflexivity | reflexivity | reflexivity | exact Hpr_next].
      + rewrite !lookup_insert_ne; [exact (Hslots k') | exact Hne | exact Hne].
  Qed.

  Lemma exact_sim_get_key f k st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    exact_sim st1 st2 ->
    let '(st1', r1) := dag_get_key (PolyStamp f) k st1 in
    let '(st2', r2) := dag_get_key (PolyStamp f) k st2 in
    exact_sim st1' st2' /\ outcome_obs_eq r1 r2.
  Proof.
    intros Hcs Hinv1 Hinv2 Hsim.
    pose proof (exact_sim_ensure_current f k st1 st2 Hcs Hinv1 Hinv2 Hsim) as Hsim1.
    pose proof (dag_get_key_inv_and_obs (PolyStamp f) k st1 Hcs Hinv1) as Hgk1.
    pose proof (dag_get_key_inv_and_obs (PolyStamp f) k st2 Hcs Hinv2) as Hgk2.
    pose proof (dag_ensure_current_inv (PolyStamp f) k st1 Hcs Hinv1) as (Hinv1_ec & _ & _ & _ & _ & sl1 & Hsl1 & Hcl1 & Hpa1).
    pose proof (dag_ensure_current_inv (PolyStamp f) k st2 Hcs Hinv2) as (Hinv2_ec & _ & _ & _ & _ & sl2 & Hsl2 & Hcl2 & Hpa2).
    assert (Hobs_r : outcome_obs_eq (dag_get_key (PolyStamp f) k st1).2 (dag_get_key (PolyStamp f) k st2).2).
    { destruct (dag_get_key (PolyStamp f) k st1) as [s1' r1], (dag_get_key (PolyStamp f) k st2) as [s2' r2].
      destruct Hgk1 as (_ & _ & _ & Ho1 & _), Hgk2 as (_ & _ & _ & Ho2 & _).
      rewrite (es_sigs st1 st2 Hsim) in Ho1. simpl.
      symmetry in Ho2. by etransitivity. }
    unfold dag_get_key in Hobs_r |- *.
    set (ec1 := dag_ensure_current (PolyStamp f) k st1) in *.
    set (ec2 := dag_ensure_current (PolyStamp f) k st2) in *.
    destruct Hsim1 as [Hsigs_ec Heffs_ec Hslots_ec].
    destruct (Hslots_ec k) as [[Hbad _] | (sl1' & sl2' & Hsl1' & Hsl2' & Hfr' & Hdp' & Hob' & Hpr')];
      [congruence|].
    rewrite Hsl1 in Hsl1'; injection Hsl1' as <-.
    rewrite Hsl2 in Hsl2'; injection Hsl2' as <-.
    rewrite Hsl1, Hsl2 in Hobs_r |- *.
    assert (Hrefill_sim :
      forall s_side,
        s_side =
        (let '(res, deps) := rule_eval (dg_sigs ec1) k in
         {| dg_sigs := dg_sigs ec1;
            dg_slots := <[k := {| ds_fresh := Clean; ds_payload := fresh_payload_of (PolyStamp f) res;
                                  ds_deps := deps; ds_observers := ds_observers sl1; ds_pins := ds_pins sl1 |}]> (dg_slots ec1);
            dg_effects := dg_effects ec1 |}) ->
        exact_sim s_side ec2).
    { intros s_side ->.
      destruct (dgi_clean_slot (PolyStamp f) ec1 Hinv1_ec k sl1 Hsl1 Hcl1) as [Hdeps1 Hpa_ec1].
      destruct (rule_eval (dg_sigs ec1) k) as [res deps] eqn:Ere1.
      simpl in Hdeps1, Hpa_ec1.
      split; simpl; [exact Hsigs_ec | exact Heffs_ec |].
      intros k'. destruct (decide (k = k')) as [<-|Hne].
      - right. rewrite lookup_insert_eq, Hsl2; simpl. eexists _, _.
        split_and!; [reflexivity | reflexivity | simpl; symmetry; exact Hcl2 | simpl; congruence | simpl; exact Hob' | simpl].
        destruct res as [vr|er];
          destruct (ds_payload sl1) as [e1|v1 [s1|]|[s1|]] eqn:Ep_s1;
          destruct (ds_payload sl2) as [e2|v2 [s2|]|[s2|]] eqn:Ep_s2;
          simpl in Hpa_ec1, Hpr' |- *; try contradiction; try congruence.
        + destruct Hpa_ec1 as (_ & _ & Hs1). congruence.
        + destruct Hpa_ec1 as (_ & _ & Hs1). congruence.
      - rewrite lookup_insert_ne; [exact (Hslots_ec k') | exact Hne]. }
    destruct (ds_payload sl1) as [e1|v1 [s1|]|[s1|]] eqn:Ep1;
      destruct (ds_payload sl2) as [e2|v2 [s2|]|[s2|]] eqn:Ep2;
      simpl in Hobs_r, Hpr'; try contradiction;
      try (split; [split; assumption | exact Hobs_r]).
    - (* Case: DPResident in ec1, DPEvicted in ec2 *)
      destruct (dgi_clean_slot (PolyStamp f) ec2 Hinv2_ec k sl2 Hsl2 Hcl2) as [Hdeps2 Hpa_ec2].
      destruct (rule_eval (dg_sigs ec2) k) as [res2 deps2] eqn:Ere2.
      rewrite Ep2 in Hpa_ec2. simpl in Hdeps2, Hpa_ec2, Hobs_r.
      split; [|exact Hobs_r].
      split; simpl; [exact Hsigs_ec | exact Heffs_ec |].
      intros k'. destruct (decide (k = k')) as [<-|Hne].
      + right. rewrite Hsl1, lookup_insert_eq; simpl. eexists _, _.
        split_and!; [reflexivity | reflexivity | simpl; exact Hcl1 | simpl; congruence | simpl; exact Hob' | simpl].
        rewrite Ep1.
        destruct res2 as [vr2|er2]; simpl in Hpa_ec2, Hpr' |- *; try contradiction; congruence.
      + rewrite lookup_insert_ne; [exact (Hslots_ec k') | exact Hne].
    - (* Case: DPEvicted in ec1, DPResident in ec2 *)
      destruct (rule_eval (dg_sigs ec1) k) as [res1 deps1] eqn:Ere1.
      simpl in Hobs_r.
      split; [apply Hrefill_sim; reflexivity | exact Hobs_r].
    - (* Case: both DPEvicted *)
      rewrite Hsigs_ec in *.
      destruct (rule_eval (dg_sigs ec2) k) as [res deps] eqn:Ere.
      simpl in Hobs_r.
      split; [|exact Hobs_r].
      split; simpl; [reflexivity | exact Heffs_ec |].
      intros k'. destruct (decide (k = k')) as [<-|Hne].
      + right. rewrite !lookup_insert_eq; simpl. eexists _, _.
        split_and!; [reflexivity | reflexivity | reflexivity | reflexivity | simpl; exact Hob' | simpl; destruct res; simpl; reflexivity].
      + rewrite !lookup_insert_ne; [exact (Hslots_ec k') | exact Hne | exact Hne].
  Qed.

  Lemma exact_sim_fold_ensure f (ks : list K) st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    exact_sim st1 st2 ->
    exact_sim (foldl (fun acc k => dag_ensure_current (PolyStamp f) k acc) st1 ks)
              (foldl (fun acc k => dag_ensure_current (PolyStamp f) k acc) st2 ks).
  Proof.
    intros Hcs. revert st1 st2.
    induction ks as [|k rest IH]; intros st1 st2 Hinv1 Hinv2 Hsim; simpl; [exact Hsim|].
    pose proof (exact_sim_ensure_current f k st1 st2 Hcs Hinv1 Hinv2 Hsim) as Hsim1.
    destruct (dag_ensure_current_inv (PolyStamp f) k st1 Hcs Hinv1) as (Hinv1' & _).
    destruct (dag_ensure_current_inv (PolyStamp f) k st2 Hcs Hinv2) as (Hinv2' & _).
    exact (IH _ _ Hinv1' Hinv2' Hsim1).
  Qed.

  Lemma exact_sim_attach_eff f eid ef_d ks st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    dg_effects st1 !! eid = Some ef_d ->
    ef_fresh ef_d = Dirty ->
    exact_sim st1 st2 ->
    exact_sim (attach_eff_to_keys (PolyStamp f) eid ks st1)
              (attach_eff_to_keys (PolyStamp f) eid ks st2).
  Proof.
    intros Hcs. revert st1 st2.
    induction ks as [|k rest IH]; intros st1 st2 Hinv1 Hinv2 Hef1 Hdirty Hsim; simpl; [exact Hsim|].
    assert (Hef2 : dg_effects st2 !! eid = Some ef_d) by (rewrite <- (es_effects st1 st2 Hsim); exact Hef1).
    destruct (attach_eff_to_keys_inv (PolyStamp f) eid ef_d [k] st1 Hcs Hinv1 Hef1 Hdirty)
      as (Hinv1_next & _ & Hef1_next & _).
    destruct (attach_eff_to_keys_inv (PolyStamp f) eid ef_d [k] st2 Hcs Hinv2 Hef2 Hdirty)
      as (Hinv2_next & _).
    simpl in Hinv1_next, Hef1_next, Hinv2_next.
    pose proof (exact_sim_get_key f k st1 st2 Hcs Hinv1 Hinv2 Hsim) as Hgk_sim.
    pose proof (dag_get_key_inv_and_obs (PolyStamp f) k st1 Hcs Hinv1) as Hgk1.
    pose proof (dag_get_key_inv_and_obs (PolyStamp f) k st2 Hcs Hinv2) as Hgk2.
    destruct (dag_get_key (PolyStamp f) k st1) as [s1_gk r1].
    destruct (dag_get_key (PolyStamp f) k st2) as [s2_gk r2].
    destruct Hgk_sim as [Hsim_gk _].
    destruct Hgk1 as (_ & _ & _ & _ & _ & sl1 & Hsl1 & _).
    destruct Hgk2 as (_ & _ & _ & _ & _ & sl2 & Hsl2 & _).
    destruct Hsim_gk as [Hsigs_gk Heffs_gk Hslots_gk].
    destruct (Hslots_gk k) as [[Hbad _] | (sl1' & sl2' & Hsl1' & Hsl2' & Hfr' & Hdp' & Hob' & Hpr')];
      [congruence|].
    rewrite Hsl1 in Hsl1'; injection Hsl1' as <-.
    rewrite Hsl2 in Hsl2'; injection Hsl2' as <-.
    rewrite Hsl1 in Hinv1_next, Hef1_next |- *.
    rewrite Hsl2 in Hinv2_next |- *.
    assert (Hsim_next :
      exact_sim
        {| dg_sigs := dg_sigs s1_gk;
           dg_slots := <[k := {| ds_fresh := ds_fresh sl1; ds_payload := ds_payload sl1; ds_deps := ds_deps sl1;
                                 ds_observers := {[eid]} ∪ ds_observers sl1; ds_pins := ds_pins sl1 |}]> (dg_slots s1_gk);
           dg_effects := dg_effects s1_gk |}
        {| dg_sigs := dg_sigs s2_gk;
           dg_slots := <[k := {| ds_fresh := ds_fresh sl2; ds_payload := ds_payload sl2; ds_deps := ds_deps sl2;
                                 ds_observers := {[eid]} ∪ ds_observers sl2; ds_pins := ds_pins sl2 |}]> (dg_slots s2_gk);
           dg_effects := dg_effects s2_gk |}).
    { split; simpl; [exact Hsigs_gk | exact Heffs_gk |].
      intros k'. destruct (decide (k = k')) as [<-|Hne].
      - right. rewrite !lookup_insert_eq; simpl. eexists _, _.
        split_and!; [reflexivity | reflexivity | simpl; exact Hfr' | simpl; exact Hdp' | simpl; rewrite Hob'; reflexivity | simpl; exact Hpr'].
      - rewrite !lookup_insert_ne; [exact (Hslots_gk k') | exact Hne | exact Hne]. }
    exact (IH _ _ Hinv1_next Hinv2_next Hef1_next Hdirty Hsim_next).
  Qed.

  Lemma exact_sim_run_one_effect f eid st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    exact_sim st1 st2 ->
    exact_sim (run_one_effect (PolyStamp f) eid st1)
              (run_one_effect (PolyStamp f) eid st2).
  Proof.
    intros Hcs Hinv1 Hinv2 Hsim.
    unfold run_one_effect.
    destruct (dg_effects st1 !! eid) as [ef|] eqn:Eef.
    2: { assert (Eef2 : dg_effects st2 !! eid = None) by (rewrite <- (es_effects st1 st2 Hsim); exact Eef).
         rewrite Eef2. exact Hsim. }
    assert (Eef2 : dg_effects st2 !! eid = Some ef) by (rewrite <- (es_effects st1 st2 Hsim); exact Eef).
    rewrite Eef2.
    set (w1 := foldl (fun acc k => dag_ensure_current (PolyStamp f) k acc) st1 (ef_keys ef)).
    set (w2 := foldl (fun acc k => dag_ensure_current (PolyStamp f) k acc) st2 (ef_keys ef)).
    cbv zeta.
    set (st_chk1 :=
      if decide (ef_fresh ef = Check) then
        match dg_effects w1 !! eid with
        | Some ef' =>
          if decide (ef_fresh ef' = Check) then
            {| dg_sigs := dg_sigs w1; dg_slots := dg_slots w1;
               dg_effects := <[eid := {| ef_fresh := Clean; ef_keys := ef_keys ef'; ef_sigs := ef_sigs ef';
                                         ef_runs := ef_runs ef'; ef_settled := ef_settled ef' |}]> (dg_effects w1) |}
          else w1
        | None => w1
        end
      else st1).
    set (st_chk2 :=
      if decide (ef_fresh ef = Check) then
        match dg_effects w2 !! eid with
        | Some ef' =>
          if decide (ef_fresh ef' = Check) then
            {| dg_sigs := dg_sigs w2; dg_slots := dg_slots w2;
               dg_effects := <[eid := {| ef_fresh := Clean; ef_keys := ef_keys ef'; ef_sigs := ef_sigs ef';
                                         ef_runs := ef_runs ef'; ef_settled := ef_settled ef' |}]> (dg_effects w2) |}
          else w2
        | None => w2
        end
      else st2).
    assert (Hchk_sim :
      dag_inv (PolyStamp f) st_chk1 /\
      dag_inv (PolyStamp f) st_chk2 /\
      exact_sim st_chk1 st_chk2).
    { subst st_chk1 st_chk2.
      destruct (decide (ef_fresh ef = Check)) as [Hischk|Hnotchk]; [|split_and!; assumption].
      pose proof (exact_sim_fold_ensure f (ef_keys ef) st1 st2 Hcs Hinv1 Hinv2 Hsim) as Hsim_w.
      destruct (fold_ensure_current_inv (PolyStamp f) (ef_keys ef) st1 Hcs Hinv1) as (Hinv1_w & _ & Heff1_w & Hks1_w).
      destruct (fold_ensure_current_inv (PolyStamp f) (ef_keys ef) st2 Hcs Hinv2) as (Hinv2_w & _ & Heff2_w & Hks2_w).
      fold w1 in Hsim_w, Hinv1_w, Heff1_w, Hks1_w.
      fold w2 in Hsim_w, Hinv2_w, Heff2_w, Hks2_w.
      destruct (dg_effects w1 !! eid) as [efw|] eqn:Eefw.
      2: { assert (Eefw2 : dg_effects w2 !! eid = None) by (rewrite <- (es_effects w1 w2 Hsim_w); exact Eefw).
           rewrite Eefw2. split_and!; assumption. }
      assert (Eefw2 : dg_effects w2 !! eid = Some efw) by (rewrite <- (es_effects w1 w2 Hsim_w); exact Eefw).
      rewrite Eefw2.
      destruct (decide (ef_fresh efw = Check)) as [Hchk_w|_]; [|split_and!; assumption].
      set (ef_cl := {| ef_fresh := Clean; ef_keys := ef_keys efw; ef_sigs := ef_sigs efw;
                       ef_runs := ef_runs efw; ef_settled := ef_settled efw |}).
      assert (Hupd_inv : forall w,
        dag_inv (PolyStamp f) w ->
        dg_effects w !! eid = Some efw ->
        ef_keys efw = ef_keys ef ->
        (forall k, k ∈ ef_keys ef -> exists sl', dg_slots w !! k = Some sl' /\ ds_fresh sl' = Clean) ->
        dag_inv (PolyStamp f) {| dg_sigs := dg_sigs w; dg_slots := dg_slots w; dg_effects := <[eid := ef_cl]> (dg_effects w) |}).
      { intros w Hinv_x Hefw_x Hk_eq Hks_x. split; simpl.
        - exact (dgi_clean_slot (PolyStamp f) w Hinv_x).
        - intros k sl eid' Hk Hobs.
          destruct (dgi_obs_sym (PolyStamp f) w Hinv_x k sl eid' Hk Hobs) as (ef0 & Hef0 & Himp0).
          destruct (decide (eid = eid')) as [<-|Hne].
          + rewrite Hefw_x in Hef0; injection Hef0 as <-.
            rewrite lookup_insert_eq. exists ef_cl. split; [reflexivity | intros _; apply Himp0; congruence].
          + rewrite lookup_insert_ne; [exists ef0; split; assumption | exact Hne].
        - intros eid' ef0 Hef0 Hnd0. rewrite lookup_insert_Some in Hef0.
          destruct Hef0 as [[<- <-]|[Hne Hef0]].
          + destruct (dgi_eff (PolyStamp f) w Hinv_x eid efw Hefw_x ltac:(congruence))
              as (slast & rlast & out0 & Heval & Hset & Hsigs_l & Hkeys_l).
            exists slast, rlast, out0. simpl. split_and!; [exact Heval | exact Hset | exact Hsigs_l |].
            intros k Hink. destruct (Hkeys_l k Hink) as (sl0 & Hsl0 & Hob0 & Htrk0 & _).
            rewrite Hk_eq in Hink. destruct (Hks_x k Hink) as (sl0' & Hsl0' & Hcl0').
            rewrite Hsl0 in Hsl0'; injection Hsl0' as <-.
            exists sl0. split_and!; [exact Hsl0 | exact Hob0 | exact Htrk0 | intros _; exact Hcl0'].
          + exact (dgi_eff (PolyStamp f) w Hinv_x eid' ef0 Hef0 Hnd0). }
      destruct (Heff1_w eid ef Eef) as (efw1 & Hefw1 & _ & _ & Hkw1 & _).
      rewrite Eefw in Hefw1; injection Hefw1 as <-.
      split_and!.
      - exact (Hupd_inv w1 Hinv1_w Eefw Hkw1 Hks1_w).
      - exact (Hupd_inv w2 Hinv2_w Eefw2 Hkw1 Hks2_w).
      - destruct Hsim_w as [Hs_w He_w Hsl_w].
        split; simpl; [exact Hs_w | rewrite He_w; reflexivity | exact Hsl_w]. }
    destruct Hchk_sim as (Hinv_c1 & Hinv_c2 & Hsim_c).
    destruct (dg_effects st_chk1 !! eid) as [ef1|] eqn:Eef1.
    2: { assert (Eef1_2 : dg_effects st_chk2 !! eid = None)
           by (rewrite <- (es_effects st_chk1 st_chk2 Hsim_c); exact Eef1).
         rewrite Eef1_2. exact Hsim_c. }
    assert (Eef1_2 : dg_effects st_chk2 !! eid = Some ef1)
      by (rewrite <- (es_effects st_chk1 st_chk2 Hsim_c); exact Eef1).
    rewrite Eef1_2.
    destruct (decide (ef_fresh ef1 = Dirty)) as [Hisdirty|_]; [|exact Hsim_c].
    set (det1 := {| dg_sigs := dg_sigs st_chk1;
                    dg_slots := detach_eff_from_all eid (dg_slots st_chk1);
                    dg_effects := dg_effects st_chk1 |}).
    set (det2 := {| dg_sigs := dg_sigs st_chk2;
                    dg_slots := detach_eff_from_all eid (dg_slots st_chk2);
                    dg_effects := dg_effects st_chk2 |}).
    destruct (detach_eff_preserves_inv (PolyStamp f) eid ef1 st_chk1 Hinv_c1 Eef1 Hisdirty) as [Hinv_d1 _].
    destruct (detach_eff_preserves_inv (PolyStamp f) eid ef1 st_chk2 Hinv_c2 Eef1_2 Hisdirty) as [Hinv_d2 _].
    fold det1 in Hinv_d1. fold det2 in Hinv_d2.
    assert (Hsim_det : exact_sim det1 det2).
    { destruct Hsim_c as [Hs_c He_c Hsl_c].
      split; simpl; [exact Hs_c | exact He_c |].
      intros k. unfold detach_eff_from_all. rewrite !lookup_fmap.
      destruct (Hsl_c k) as [[Hn1 Ho2] | (sl1 & sl2 & Hsl1 & Hsl2 & Hfr & Hdp & Hob & Hpr)].
      - left. rewrite Hn1; simpl. split; [reflexivity|].
        intros sl2' Hsl2'. destruct (dg_slots st_chk2 !! k) as [sl2_0|] eqn:E20; simpl in Hsl2'; [|discriminate].
        injection Hsl2' as <-. simpl. specialize (Ho2 sl2_0 eq_refl). set_solver.
      - right. rewrite Hsl1, Hsl2; simpl. eexists _, _.
        split_and!; [reflexivity | reflexivity | simpl; exact Hfr | simpl; exact Hdp | simpl; rewrite Hob; reflexivity | simpl; exact Hpr]. }
    assert (Heval_eq :
      eff_eval eid (dg_sigs det1) (fun k => (dag_get_key (PolyStamp f) k det1).2) =
      eff_eval eid (dg_sigs det2) (fun k => (dag_get_key (PolyStamp f) k det2).2)).
    { pose proof (eff_congruent eid (dg_sigs det1) (dg_sigs det2)
                    (fun k => (dag_get_key (PolyStamp f) k det1).2)
                    (fun k => (dag_get_key (PolyStamp f) k det2).2)) as Hcong.
      destruct (eff_eval eid (dg_sigs det1) (fun k => (dag_get_key (PolyStamp f) k det1).2)) as [[out ks] ss].
      apply Hcong.
      - intros sig _. rewrite (es_sigs det1 det2 Hsim_det). reflexivity.
      - intros k _.
        pose proof (exact_sim_get_key f k det1 det2 Hcs Hinv_d1 Hinv_d2 Hsim_det) as Hgk_k.
        destruct (dag_get_key (PolyStamp f) k det1), (dag_get_key (PolyStamp f) k det2).
        exact (proj2 Hgk_k). }
    rewrite Heval_eq.
    destruct (eff_eval eid (dg_sigs det2) (fun k => (dag_get_key (PolyStamp f) k det2).2)) as [[out ks] ss].
    pose proof (exact_sim_attach_eff f eid ef1 ks det1 det2 Hcs Hinv_d1 Hinv_d2 Eef1 Hisdirty Hsim_det) as Hsim_att.
    destruct Hsim_att as [Hs_att He_att Hsl_att].
    split; simpl; [exact Hs_att | rewrite He_att; reflexivity | exact Hsl_att].
  Qed.

  Lemma exact_sim_flush f st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    exact_sim st1 st2 ->
    exact_sim (dag_flush (PolyStamp f) st1) (dag_flush (PolyStamp f) st2).
  Proof.
    intros Hcs Hinv1 Hinv2 Hsim.
    unfold dag_flush.
    generalize all_effects as l.
    intros l. revert st1 st2 Hinv1 Hinv2 Hsim.
    induction l as [|e0 rest IH]; intros st1 st2 Hinv1 Hinv2 Hsim; simpl; [exact Hsim|].
    pose proof (exact_sim_run_one_effect f e0 st1 st2 Hcs Hinv1 Hinv2 Hsim) as Hsim1.
    destruct (run_one_effect_inv_and_clean (PolyStamp f) e0 st1 Hcs Hinv1) as (Hinv1' & _).
    destruct (run_one_effect_inv_and_clean (PolyStamp f) e0 st2 Hcs Hinv2) as (Hinv2' & _).
    exact (IH _ _ Hinv1' Hinv2' Hsim1).
  Qed.

  Lemma elem_of_foldr_check_effs_inv sig (l : list (K * dslot)) eid :
    eid ∈ foldr (fun p (acc : gset EffId) =>
                   if bool_decide (sig ∈ ds_deps p.2) then ds_observers p.2 ∪ acc else acc) ∅ l ->
    exists k sl, (k, sl) ∈ l /\ sig ∈ ds_deps sl /\ eid ∈ ds_observers sl.
  Proof.
    induction l as [|[k0 sl0] rest IH]; simpl.
    - set_solver.
    - destruct (bool_decide (sig ∈ ds_deps sl0)) eqn:Esig.
      + apply bool_decide_eq_true in Esig.
        intros [Hin0|Hin_r]%elem_of_union.
        * exists k0, sl0. split_and!; [left | exact Esig | exact Hin0].
        * destruct (IH Hin_r) as (k & sl & Hk & Hs & Ho).
          exists k, sl. split_and!; [by right | exact Hs | exact Ho].
      + intros Hin_r.
        destruct (IH Hin_r) as (k & sl & Hk & Hs & Ho).
        exists k, sl. split_and!; [by right | exact Hs | exact Ho].
  Qed.

  Lemma exact_sim_write sig sv st1 st2 :
    exact_sim st1 st2 ->
    exact_sim (dag_write sig sv st1) (dag_write sig sv st2).
  Proof.
    intros [Hsigs Heffs Hslots].
    unfold dag_write. rewrite Hsigs.
    destruct (decide (dg_sigs st2 !! sig = Some sv)); [split; assumption|].
    cbv zeta.
    set (check1 :=
      foldr (fun p acc =>
               if bool_decide (sig ∈ ds_deps p.2) then ds_observers p.2 ∪ acc else acc)
        ∅ (map_to_list (dg_slots st1))).
    set (check2 :=
      foldr (fun p acc =>
               if bool_decide (sig ∈ ds_deps p.2) then ds_observers p.2 ∪ acc else acc)
        ∅ (map_to_list (dg_slots st2))).
    assert (Hchk_eq : check1 = check2).
    { apply set_eq. intros eid. split.
      - intros (k & sl1 & Hk1%elem_of_map_to_list & Hs1 & Ho1)%elem_of_foldr_check_effs_inv.
        destruct (Hslots k) as [[Hbad _] | (s1 & s2 & Hs1' & Hs2' & _ & Hdp & Hob & _)]; [congruence|].
        rewrite Hk1 in Hs1'; injection Hs1' as <-.
        rewrite Hdp in Hs1. rewrite Hob in Ho1.
        eapply elem_of_foldr_check_effs; [by apply elem_of_map_to_list | exact Hs1 | exact Ho1].
      - intros (k & sl2 & Hk2%elem_of_map_to_list & Hs2 & Ho2)%elem_of_foldr_check_effs_inv.
        destruct (Hslots k) as [[_ Hempty] | (s1 & s2 & Hs1' & Hs2' & _ & Hdp & Hob & _)].
        + specialize (Hempty sl2 Hk2). set_solver.
        + rewrite Hk2 in Hs2'; injection Hs2' as <-.
          rewrite <- Hdp in Hs2. rewrite <- Hob in Ho2.
          eapply elem_of_foldr_check_effs; [by apply elem_of_map_to_list | exact Hs2 | exact Ho2]. }
    split; simpl; [reflexivity | rewrite Hchk_eq, Heffs; reflexivity |].
    intros k. rewrite !lookup_fmap.
    destruct (Hslots k) as [[Hn1 Ho2] | (sl1 & sl2 & Hsl1 & Hsl2 & Hfr & Hdp & Hob & Hpr)].
    - left. rewrite Hn1; simpl. split; [reflexivity|].
      intros sl2' Hsl2'. destruct (dg_slots st2 !! k) as [sl2_0|] eqn:E20; simpl in Hsl2'; [|discriminate].
      injection Hsl2' as <-. specialize (Ho2 sl2_0 eq_refl).
      destruct (bool_decide (sig ∈ ds_deps sl2_0)); exact Ho2.
    - right. rewrite Hsl1, Hsl2; simpl; rewrite Hdp.
      destruct (bool_decide (sig ∈ ds_deps sl2)); eexists _, _;
        split_and!; [reflexivity | reflexivity | ..]; simpl; try reflexivity; assumption.
  Qed.

  Lemma exact_sim_step f act st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    exact_sim st1 st2 ->
    let '(st1', mr1) := dag_step (PolyStamp f) true act st1 in
    let '(st2', mr2) := dag_step (PolyStamp f) false act st2 in
    exact_sim st1' st2' /\
    match mr1, mr2 with
    | None, None => True
    | Some r1, Some r2 => outcome_obs_eq r1 r2
    | _, _ => False
    end.
  Proof.
    intros Hcs Hinv1 Hinv2 Hsim.
    destruct act as [sig sv | k | | k | k]; simpl.
    - split; [exact (exact_sim_write sig sv st1 st2 Hsim) | exact I].
    - pose proof (exact_sim_get_key f k st1 st2 Hcs Hinv1 Hinv2 Hsim) as Hgk.
      destruct (dag_get_key (PolyStamp f) k st1) as [s1' r1].
      destruct (dag_get_key (PolyStamp f) k st2) as [s2' r2].
      exact Hgk.
    - split; [exact (exact_sim_flush f st1 st2 Hcs Hinv1 Hinv2 Hsim) | exact I].
    - destruct (dg_slots st1 !! k) as [sl1|] eqn:Esl1; [|split; [exact Hsim | exact I]].
      destruct (bool_decide (ds_pins sl1 = 0)); [|split; [exact Hsim | exact I]].
      split; [|exact I].
      destruct Hsim as [Hsigs Heffs Hslots].
      destruct (Hslots k) as [[Hbad _] | (s1 & s2 & Hs1 & Hs2 & Hfr & Hdp & Hob & Hpr)]; [congruence|].
      rewrite Esl1 in Hs1; injection Hs1 as <-.
      split; simpl; [exact Hsigs | exact Heffs |].
      intros k'. destruct (decide (k = k')) as [<-|Hne].
      + right. rewrite lookup_insert_eq, Hs2; simpl. eexists _, _.
        split_and!; [reflexivity | reflexivity | simpl; exact Hfr | simpl; exact Hdp | simpl; exact Hob | simpl].
        destruct (ds_payload sl1) as [e1|v1 [st0|]|[st0|]] eqn:Ep_s1;
          destruct (ds_payload s2) as [e2|v2 [st2'|]|[st2'|]] eqn:Ep_s2;
          simpl in Hpr |- *; try contradiction; exact Hpr.
      + rewrite lookup_insert_ne; [exact (Hslots k') | exact Hne].
    - destruct (dg_slots st1 !! k) as [sl1|] eqn:Esl1; [|split; [exact Hsim | exact I]].
      destruct (bool_decide (ds_pins sl1 = 0) && bool_decide (ds_observers sl1 = ∅)) eqn:Eg;
        [|split; [exact Hsim | exact I]].
      apply andb_true_iff in Eg as [_ Hempty1].
      apply bool_decide_eq_true in Hempty1.
      split; [|exact I].
      destruct Hsim as [Hsigs Heffs Hslots].
      destruct (Hslots k) as [[Hbad _] | (s1 & s2 & Hs1 & Hs2 & _ & _ & Hob & _)]; [congruence|].
      rewrite Esl1 in Hs1; injection Hs1 as <-.
      split; simpl; [exact Hsigs | exact Heffs |].
      intros k'. destruct (decide (k = k')) as [<-|Hne].
      + left. rewrite lookup_delete_eq. split; [reflexivity|].
        intros sl2' Hsl2'. rewrite Hs2 in Hsl2'; injection Hsl2' as <-. congruence.
      + rewrite lookup_delete_ne; [exact (Hslots k') | exact Hne].
  Qed.

  Fixpoint strip_evictions (tr : list dact) : list dact :=
    match tr with
    | [] => []
    | ActEvictPayload _ :: rest | ActRetireKey _ :: rest => strip_evictions rest
    | act :: rest => act :: strip_evictions rest
    end.

  Lemma dag_run_false_strip cm tr st :
    dag_run_fueled (length tr) cm false tr st =
    dag_run_fueled (length (strip_evictions tr)) cm false (strip_evictions tr) st.
  Proof.
    revert st.
    induction tr as [|act rest IH]; intros st; [reflexivity|].
    destruct act as [sig sv | k | | k | k]; simpl.
    - rewrite (IH (dag_write sig sv st)). reflexivity.
    - destruct (dag_get_key cm k st) as [st1 r1]. rewrite (IH st1). reflexivity.
    - rewrite (IH (dag_flush cm st)). reflexivity.
    - rewrite <- (IH st). destruct (dag_run_fueled (length rest) cm false rest st) as [[? ?]|]; reflexivity.
    - rewrite <- (IH st). destruct (dag_run_fueled (length rest) cm false rest st) as [[? ?]|]; reflexivity.
  Qed.

  Lemma dag_run_fueled_total cm evict_enabled tr st :
    exists st' outs,
      dag_run_fueled (length tr) cm evict_enabled tr st = Some (st', outs).
  Proof.
    revert st.
    induction tr as [|act rest IH]; intros st; simpl.
    - eexists _, _. reflexivity.
    - destruct (dag_step cm evict_enabled act st) as [st1 mres].
      destruct (IH st1) as (st2 & outs & Hrun).
      rewrite Hrun. eexists _, _. reflexivity.
  Qed.

  Lemma dag_run_fueled_monotone fuel1 fuel2 cm evict_enabled tr st res :
    fuel1 <= fuel2 ->
    dag_run_fueled fuel1 cm evict_enabled tr st = Some res ->
    dag_run_fueled fuel2 cm evict_enabled tr st = Some res.
  Proof.
    revert fuel1 fuel2 st res.
    induction tr as [|act rest IH]; intros fuel1 fuel2 st res Hle Hrun.
    - destruct fuel1, fuel2; exact Hrun.
    - destruct fuel1 as [|f1]; [discriminate|].
      destruct fuel2 as [|f2]; [lia|].
      simpl in Hrun |- *.
      destruct (dag_step cm evict_enabled act st) as [st1 mr].
      destruct (dag_run_fueled f1 cm evict_enabled rest st1) as [[st2 outs]|] eqn:Er1; [|discriminate].
      rewrite (IH f1 f2 st1 (st2, outs) ltac:(lia) Er1). exact Hrun.
  Qed.

  Lemma dag_run_fueled_det fuel1 fuel2 cm evict_enabled tr st res1 res2 :
    dag_run_fueled fuel1 cm evict_enabled tr st = Some res1 ->
    dag_run_fueled fuel2 cm evict_enabled tr st = Some res2 ->
    res1 = res2.
  Proof.
    intros Ha Hb.
    pose proof (dag_run_fueled_monotone fuel1 (fuel1 + fuel2) cm evict_enabled tr st res1 ltac:(lia) Ha) as Hmax1.
    pose proof (dag_run_fueled_monotone fuel2 (fuel1 + fuel2) cm evict_enabled tr st res2 ltac:(lia) Hb) as Hmax2.
    congruence.
  Qed.

  Lemma exact_sim_init sigs0 :
    exact_sim (init_dag_state sigs0) (init_dag_state sigs0).
  Proof.
    split; simpl; [reflexivity | reflexivity |].
    intros k. left. rewrite lookup_empty. split; [reflexivity | intros; discriminate].
  Qed.

  Lemma exact_sim_trace f tr st1 st2 :
    cutoff_sound (PolyStamp f) ->
    dag_inv (PolyStamp f) st1 ->
    dag_inv (PolyStamp f) st2 ->
    exact_sim st1 st2 ->
    exists st1' outs1 st2' outs2,
      dag_run_fueled (length tr) (PolyStamp f) true tr st1 = Some (st1', outs1) /\
      dag_run_fueled (length tr) (PolyStamp f) false tr st2 = Some (st2', outs2) /\
      dag_inv (PolyStamp f) st1' /\
      dag_inv (PolyStamp f) st2' /\
      exact_sim st1' st2' /\
      list_outcome_obs_eq outs1 outs2.
  Proof.
    intros Hcs. revert st1 st2.
    induction tr as [|act rest IH]; intros st1 st2 Hinv1 Hinv2 Hsim; simpl.
    - exists st1, [], st2, []. split_and!; [reflexivity | reflexivity | exact Hinv1 | exact Hinv2 | exact Hsim | exact I].
    - pose proof (exact_sim_step f act st1 st2 Hcs Hinv1 Hinv2 Hsim) as Hstep.
      pose proof (dag_step_inv (PolyStamp f) true act st1 Hcs Hinv1) as Hinv1_s.
      pose proof (dag_step_inv (PolyStamp f) false act st2 Hcs Hinv2) as Hinv2_s.
      destruct (dag_step (PolyStamp f) true act st1) as [s1 mr1].
      destruct (dag_step (PolyStamp f) false act st2) as [s2 mr2].
      destruct Hstep as [Hsim_s Hmr].
      destruct Hinv1_s as [Hinv1' _], Hinv2_s as [Hinv2' _].
      destruct (IH s1 s2 Hinv1' Hinv2' Hsim_s)
        as (st1' & outs1 & st2' & outs2 & Hr1 & Hr2 & Hi1 & Hi2 & Hs' & Ho').
      rewrite Hr1, Hr2.
      eexists _, _, _, _.
      split_and!; [reflexivity | reflexivity | exact Hi1 | exact Hi2 | exact Hs' |].
      destruct mr1 as [r1|], mr2 as [r2|]; try contradiction; simpl; [split; assumption | exact Ho'].
  Qed.

  (**md
  **`T9a`: Exact Forward Simulation (`CutoffStamp`, Ruling R2).**
  Under `cutoff_sound (PolyStamp stamp_of)`, for EVERY demonic schedule `tr_ev` of `ActEvictPayload` and `ActRetireKey` interleaved with user writes, reads, and flushes, `MemoTable` (`evict_enabled = true`) produces `obs_eq` read answers AND the **exact same `dg_effects` map** (identical `ef_runs`, `ef_settled`, `ef_fresh`, `ef_keys`, and `ef_sigs`) as the unbounded memo family (`evict_enabled = false`) on `strip_evictions tr_ev`.
  *)
  Theorem memotable_exact_refines_family stamp_of sigs0 tr_ev fuel_ev st_ev outs_ev :
    cutoff_sound (PolyStamp stamp_of) ->
    dag_run_fueled fuel_ev (PolyStamp stamp_of) true tr_ev (init_dag_state sigs0) = Some (st_ev, outs_ev) ->
    let tr_unb := strip_evictions tr_ev in
    exists st_unb outs_unb,
      dag_run_fueled (length tr_unb) (PolyStamp stamp_of) false tr_unb (init_dag_state sigs0) =
        Some (st_unb, outs_unb) /\
      list_outcome_obs_eq outs_ev outs_unb /\
      dg_sigs st_ev = dg_sigs st_unb /\
      dg_effects st_ev = dg_effects st_unb /\
      (forall eid ef, dg_effects st_ev !! eid = Some ef ->
         exists ef_u, dg_effects st_unb !! eid = Some ef_u /\
                      ef_runs ef = ef_runs ef_u /\
                      ef_settled ef = ef_settled ef_u).
  Proof.
    intros Hcs Hrun_ev tr_unb.
    destruct (exact_sim_trace stamp_of tr_ev (init_dag_state sigs0) (init_dag_state sigs0)
                Hcs (dag_inv_init _ sigs0) (dag_inv_init _ sigs0) (exact_sim_init sigs0))
      as (st1' & outs1 & st2' & outs2 & Hr1 & Hr2 & _ & _ & Hsim' & Houts).
    pose proof (dag_run_fueled_det _ _ _ _ _ _ _ _ Hrun_ev Hr1) as Heq1.
    injection Heq1 as <- <-.
    rewrite dag_run_false_strip in Hr2. fold tr_unb in Hr2.
    exists st2', outs2.
    destruct Hsim' as [Hsigs' Heffs' _].
    split_and!; [exact Hr2 | exact Houts | exact Hsigs' | exact Heffs' |].
    intros eid ef Hef. rewrite Heffs' in Hef. exists ef. split_and!; auto.
  Qed.

  (** ** Settled forward simulation for `PolyComparer` (`T9b`) and general trace invariance *)

  Lemma dag_sigs_trace cm tr st1 st2 :
    cutoff_sound cm ->
    dag_inv cm st1 ->
    dag_inv cm st2 ->
    dg_sigs st1 = dg_sigs st2 ->
    exists st1' outs1 st2' outs2,
      dag_run_fueled (length tr) cm true tr st1 = Some (st1', outs1) /\
      dag_run_fueled (length tr) cm false tr st2 = Some (st2', outs2) /\
      dag_inv cm st1' /\
      dag_inv cm st2' /\
      dg_sigs st1' = dg_sigs st2' /\
      list_outcome_obs_eq outs1 outs2.
  Proof.
    intros Hcs. revert st1 st2.
    induction tr as [|act rest IH]; intros st1 st2 Hinv1 Hinv2 Hsigs; simpl.
    - exists st1, [], st2, []. split_and!; [reflexivity | reflexivity | exact Hinv1 | exact Hinv2 | exact Hsigs | exact I].
    - pose proof (dag_step_inv cm true act st1 Hcs Hinv1) as Hstep1.
      pose proof (dag_step_inv cm false act st2 Hcs Hinv2) as Hstep2.
      assert (Hsigs_next : dg_sigs (dag_step cm true act st1).1 = dg_sigs (dag_step cm false act st2).1).
      { destruct act as [sig sv | k | | k | k]; simpl.
        - unfold dag_write. rewrite Hsigs. case_decide; [exact Hsigs | reflexivity].
        - pose proof (dag_get_key_inv_and_obs cm k st1 Hcs Hinv1) as Hgk1.
          pose proof (dag_get_key_inv_and_obs cm k st2 Hcs Hinv2) as Hgk2.
          destruct (dag_get_key cm k st1), (dag_get_key cm k st2).
          destruct Hgk1 as (_ & Hs1 & _), Hgk2 as (_ & Hs2 & _). simpl. congruence.
        - destruct (dag_flush_inv_and_quiescent cm st1 Hcs Hinv1) as (_ & Hs1 & _).
          destruct (dag_flush_inv_and_quiescent cm st2 Hcs Hinv2) as (_ & Hs2 & _).
          congruence.
        - destruct (dg_slots st1 !! k) as [sl1|]; [case_bool_decide | ]; exact Hsigs.
        - destruct (dg_slots st1 !! k) as [sl1|]; [repeat case_bool_decide | ]; exact Hsigs. }
      destruct (dag_step cm true act st1) as [s1 mr1] eqn:Es1.
      destruct (dag_step cm false act st2) as [s2 mr2] eqn:Es2.
      simpl in Hsigs_next.
      destruct Hstep1 as [Hinv1' Hget1], Hstep2 as [Hinv2' Hget2].
      destruct (IH s1 s2 Hinv1' Hinv2' Hsigs_next)
        as (st1' & outs1 & st2' & outs2 & Hr1 & Hr2 & Hi1 & Hi2 & Hs' & Ho').
      rewrite Hr1, Hr2.
      eexists _, _, _, _.
      split_and!; [reflexivity | reflexivity | exact Hi1 | exact Hi2 | exact Hs' |].
      destruct act as [sig sv | k | | k | k].
      + simpl in Es1, Es2; simplify_eq/=; exact Ho'.
      + simpl in Es1, Es2.
        destruct (dag_get_key cm k st1) as [g1 r1], (dag_get_key cm k st2) as [g2 r2].
        simplify_eq/=.
        pose proof (Hget1 k r1 eq_refl eq_refl) as Ho1.
        pose proof (Hget2 k r2 eq_refl eq_refl) as Ho2.
        rewrite Hsigs in Ho1. symmetry in Ho2.
        split; [by etransitivity | exact Ho'].
      + simpl in Es1, Es2; simplify_eq/=; exact Ho'.
      + simpl in Es1, Es2.
        assert (mr1 = None) by (revert Es1; destruct (dg_slots st1 !! k); [case_bool_decide|]; intros Es1; simplify_eq/=; reflexivity).
        simplify_eq/=; exact Ho'.
      + simpl in Es1, Es2.
        assert (mr1 = None) by (revert Es1; destruct (dg_slots st1 !! k); [repeat case_bool_decide|]; intros Es1; simplify_eq/=; reflexivity).
        simplify_eq/=; exact Ho'.
  Qed.

  Lemma dag_run_fueled_app tr1 tr2 cm evict_enabled st :
    forall st1 outs1 st2 outs2,
      dag_run_fueled (length tr1) cm evict_enabled tr1 st = Some (st1, outs1) ->
      dag_run_fueled (length tr2) cm evict_enabled tr2 st1 = Some (st2, outs2) ->
      dag_run_fueled (length (tr1 ++ tr2)) cm evict_enabled (tr1 ++ tr2) st = Some (st2, outs1 ++ outs2).
  Proof.
    revert st.
    induction tr1 as [|act rest IH]; intros st st0 outs1 st2 outs2 Hr1 Hr2; simpl in *.
    - injection Hr1 as <- <-. exact Hr2.
    - destruct (dag_step cm evict_enabled act st) as [s_mid mr].
      destruct (dag_run_fueled (length rest) cm evict_enabled rest s_mid) as [[s_end o_rest]|] eqn:Erest; [|discriminate].
      injection Hr1 as <- <-.
      rewrite (IH s_mid s_end o_rest st2 outs2 Erest Hr2).
      destruct mr; reflexivity.
  Qed.

  Lemma init_effs_member sigs0 eid :
    eid ∈ all_effects ->
    exists ef0, dg_effects (init_dag_state sigs0) !! eid = Some ef0.
  Proof.
    unfold init_dag_state; simpl.
    induction all_effects as [|e0 rest IH]; intros Hin; simpl.
    - inversion Hin.
    - apply elem_of_cons in Hin as [->|Hin].
      + rewrite lookup_insert_eq. eexists. reflexivity.
      + destruct (decide (eid = e0)) as [->|Hne].
        * rewrite lookup_insert_eq. eexists. reflexivity.
        * rewrite lookup_insert_ne; [exact (IH Hin) | symmetry; exact Hne].
  Qed.

  Lemma dag_step_preserves_eff_dom cm evict_enabled act st eid :
    (exists ef, dg_effects st !! eid = Some ef) ->
    exists ef', dg_effects (dag_step cm evict_enabled act st).1 !! eid = Some ef'.
  Proof.
    intros [ef Hef].
    destruct act as [sig sv | k | | k | k]; simpl.
    - unfold dag_write. case_decide; [eauto|].
      simpl. rewrite lookup_fmap, lookup_map_effects_in, Hef; simpl. eexists; reflexivity.
    - unfold dag_get_key. cbv zeta.
      set (ec := dag_ensure_current cm k st).
      assert (Hec : exists ef1, dg_effects ec !! eid = Some ef1).
      { unfold ec, dag_ensure_current. cbv zeta.
        destruct (rule_eval (dg_sigs st) k) as [r0 d0].
        destruct (dg_slots st !! k) as [sl|]; simpl; [|eauto].
        destruct (decide (ds_fresh sl = Clean)); [eauto|].
        destruct (poly_recompute_payload cm (ds_payload sl) r0) as [b np0].
        simpl. destruct b; [rewrite lookup_map_effects_in, Hef; simpl; eexists; reflexivity | eauto]. }
      destruct (dg_slots ec !! k) as [slk|]; [destruct (ds_payload slk); try exact Hec; destruct (rule_eval (dg_sigs ec) k); exact Hec | destruct (rule_eval (dg_sigs ec) k); exact Hec].
    - unfold dag_flush. generalize all_effects as l. intros l.
      revert st ef Hef.
      induction l as [|e0 rest IH]; intros st ef Hef; simpl; [eauto|].
      assert (Hro : exists ef1, dg_effects (run_one_effect cm e0 st) !! eid = Some ef1).
      { unfold run_one_effect.
        destruct (dg_effects st !! e0) as [efe0|] eqn:Ee0; [|eauto].
        assert (Hchk : forall (s_w : dstate), (exists ef_x, dg_effects s_w !! eid = Some ef_x) ->
          exists ef_y, dg_effects (match dg_effects s_w !! e0 with
            | Some ef' => if decide (ef_fresh ef' = Check) then
                {| dg_sigs := dg_sigs s_w; dg_slots := dg_slots s_w;
                   dg_effects := <[e0 := {| ef_fresh := Clean; ef_keys := ef_keys ef'; ef_sigs := ef_sigs ef';
                                            ef_runs := ef_runs ef'; ef_settled := ef_settled ef' |}]> (dg_effects s_w) |}
              else s_w
            | None => s_w end) !! eid = Some ef_y).
        { intros s_w [ef_x Hef_x].
          destruct (dg_effects s_w !! e0) as [ef'|]; [|eauto].
          destruct (decide (ef_fresh ef' = Check)); [|eauto].
          simpl. destruct (decide (e0 = eid)) as [<-|Hne];
            [rewrite lookup_insert_eq; eauto | rewrite lookup_insert_ne; eauto]. }
        assert (Hwalk_dom : forall (ks : list K) (s0 : dstate), (exists efx, dg_effects s0 !! eid = Some efx) ->
          exists efy, dg_effects (foldl (fun acc k => dag_ensure_current cm k acc) s0 ks) !! eid = Some efy).
        { induction ks as [|k0 r0 IHw]; intros s0 [efx Hefx]; simpl; [eauto|].
          apply IHw. unfold dag_ensure_current. cbv zeta.
          destruct (rule_eval (dg_sigs s0) k0) as [rx dx].
          destruct (dg_slots s0 !! k0) as [sl0|]; simpl; [|eauto].
          destruct (decide (ds_fresh sl0 = Clean)); [eauto|].
          destruct (poly_recompute_payload cm (ds_payload sl0) rx) as [b npx].
          simpl. destruct b; [rewrite lookup_map_effects_in, Hefx; simpl; eauto | eauto]. }
        set (s_w0 := foldl (fun acc k => dag_ensure_current cm k acc) st (ef_keys efe0)).
        cbv zeta.
        set (st_c := if decide (ef_fresh efe0 = Check) then
          match dg_effects s_w0 !! e0 with
          | Some ef' => if decide (ef_fresh ef' = Check) then
              {| dg_sigs := dg_sigs s_w0; dg_slots := dg_slots s_w0;
                 dg_effects := <[e0 := {| ef_fresh := Clean; ef_keys := ef_keys ef'; ef_sigs := ef_sigs ef';
                                          ef_runs := ef_runs ef'; ef_settled := ef_settled ef' |}]> (dg_effects s_w0) |}
            else s_w0
          | None => s_w0 end else st).
        assert (Hst_chk : exists efc, dg_effects st_c !! eid = Some efc).
        { subst st_c s_w0. destruct (decide (ef_fresh efe0 = Check)); [apply Hchk, Hwalk_dom; eauto | eauto]. }
        destruct Hst_chk as [efc Hefc].
        destruct (dg_effects st_c !! e0) as [ef1|]; [|eauto].
        destruct (decide (ef_fresh ef1 = Dirty)); [|eauto].
        simpl.
        destruct (eff_eval e0 (dg_sigs st_c) (fun k1 => (dag_get_key cm k1 {| dg_sigs := dg_sigs st_c; dg_slots := detach_eff_from_all e0 (dg_slots st_c); dg_effects := dg_effects st_c |}).2)) as [[out ks] ss].
        simpl. destruct (decide (e0 = eid)) as [<-|Hne]; [rewrite lookup_insert_eq; eauto|].
        rewrite lookup_insert_ne; [|exact Hne].
        set (s_init := {| dg_sigs := dg_sigs st_c; dg_slots := detach_eff_from_all e0 (dg_slots st_c); dg_effects := dg_effects st_c |}).
        assert (Hs0 : exists efx, dg_effects s_init !! eid = Some efx) by (exists efc; exact Hefc).
        unfold attach_eff_to_keys. generalize ks s_init Hs0.
        intros ks0. induction ks0 as [|k0 r0 IHa]; intros s0 [efx Hefx]; simpl; [eauto|].
        apply IHa. unfold dag_get_key. cbv zeta.
        set (ec := dag_ensure_current cm k0 s0).
        assert (Hec : exists efy, dg_effects ec !! eid = Some efy).
        { unfold ec, dag_ensure_current. cbv zeta.
          destruct (rule_eval (dg_sigs s0) k0) as [rx dx].
          destruct (dg_slots s0 !! k0) as [sl0|]; simpl; [|eauto].
          destruct (decide (ds_fresh sl0 = Clean)); [eauto|].
          destruct (poly_recompute_payload cm (ds_payload sl0) rx) as [b npx].
          simpl. destruct b; [rewrite lookup_map_effects_in, Hefx; simpl; eauto | eauto]. }
        destruct (dg_slots ec !! k0) as [slk|] eqn:Eslk.
        - destruct (ds_payload slk);
            [simpl; rewrite Eslk; exact Hec
            | simpl; rewrite Eslk; exact Hec
            | destruct (rule_eval (dg_sigs ec) k0); simpl; rewrite lookup_insert_eq; exact Hec].
        - destruct (rule_eval (dg_sigs ec) k0); simpl; rewrite Eslk; exact Hec. }
      destruct Hro as [ef1 Hef1]. exact (IH _ ef1 Hef1).
    - destruct (negb evict_enabled); [eauto|].
      destruct (dg_slots st !! k); [case_bool_decide; eauto | eauto].
    - destruct (negb evict_enabled); [eauto|].
      destruct (dg_slots st !! k); [repeat case_bool_decide; eauto | eauto].
  Qed.

  Lemma dag_run_preserves_eff_dom cm evict_enabled tr st st' outs eid :
    dag_run_fueled (length tr) cm evict_enabled tr st = Some (st', outs) ->
    (exists ef, dg_effects st !! eid = Some ef) ->
    exists ef', dg_effects st' !! eid = Some ef'.
  Proof.
    revert st st' outs.
    induction tr as [|act rest IH]; intros st st' outs Hrun Hdom; simpl in Hrun.
    - injection Hrun as <- _. exact Hdom.
    - pose proof (dag_step_preserves_eff_dom cm evict_enabled act st eid Hdom) as Hdom1.
      destruct (dag_step cm evict_enabled act st) as [st1 mr].
      destruct (dag_run_fueled (length rest) cm evict_enabled rest st1) as [[st2 o2]|] eqn:Er; [|discriminate].
      injection Hrun as <- _.
      exact (IH st1 st2 o2 Er Hdom1).
  Qed.

  (**md
  **`T9b`: Settled Forward Simulation (`CutoffComparer`, Ruling R2).**
  Under `cutoff_sound (PolyComparer eq_V)`, for EVERY demonic schedule `tr_ev` of `ActEvictPayload` and `ActRetireKey`, `MemoTable` (`evict_enabled = true`) produces `obs_eq` read answers for all `ActGet` queries across the entire trace, and at every quiescent flush (`tr_ev ++ [ActFlush]`) settles every live `Effect` (`eid ∈ all_effects`) to the exact same `ef_settled` output as the unbounded memo family (`evict_enabled = false`) on `strip_evictions tr_ev ++ [ActFlush]`.
  *)
  Theorem memotable_settled_refines_family eq_V sigs0 tr_ev fuel_ev st_ev outs_ev :
    cutoff_sound (PolyComparer eq_V) ->
    dag_run_fueled fuel_ev (PolyComparer eq_V) true (tr_ev ++ [ActFlush]) (init_dag_state sigs0) =
      Some (st_ev, outs_ev) ->
    let tr_unb := strip_evictions tr_ev in
    exists st_unb outs_unb,
      dag_run_fueled (length (tr_unb ++ [ActFlush])) (PolyComparer eq_V) false
        (tr_unb ++ [ActFlush]) (init_dag_state sigs0) = Some (st_unb, outs_unb) /\
      list_outcome_obs_eq outs_ev outs_unb /\
      dg_sigs st_ev = dg_sigs st_unb /\
      (forall eid, eid ∈ all_effects ->
         exists ef_ev ef_unb,
           dg_effects st_ev !! eid = Some ef_ev /\
           dg_effects st_unb !! eid = Some ef_unb /\
           ef_fresh ef_ev = Clean /\
           ef_fresh ef_unb = Clean /\
           ef_settled ef_ev = ef_settled ef_unb).
  Proof.
    intros Hcs Hrun_ev tr_unb.
    destruct (dag_sigs_trace (PolyComparer eq_V) tr_ev
                (init_dag_state sigs0) (init_dag_state sigs0)
                Hcs (dag_inv_init _ sigs0) (dag_inv_init _ sigs0) eq_refl)
      as (s_mid1 & o_mid1 & s_mid2 & o_mid2 & Hr_mid1 & Hr_mid2 & Hinv_mid1 & Hinv_mid2 & Hsigs_mid & Houts_mid).
    assert (Hr_fl1 : dag_run_fueled 1 (PolyComparer eq_V) true [ActFlush] s_mid1 = Some (dag_flush (PolyComparer eq_V) s_mid1, []))
      by reflexivity.
    assert (Hr_fl2 : dag_run_fueled 1 (PolyComparer eq_V) false [ActFlush] s_mid2 = Some (dag_flush (PolyComparer eq_V) s_mid2, []))
      by reflexivity.
    pose proof (dag_run_fueled_app tr_ev [ActFlush] (PolyComparer eq_V) true (init_dag_state sigs0)
                  s_mid1 o_mid1 (dag_flush (PolyComparer eq_V) s_mid1) [] Hr_mid1 Hr_fl1) as Hfull1.
    pose proof (dag_run_fueled_app tr_ev [ActFlush] (PolyComparer eq_V) false (init_dag_state sigs0)
                  s_mid2 o_mid2 (dag_flush (PolyComparer eq_V) s_mid2) [] Hr_mid2 Hr_fl2) as Hfull2.
    rewrite !app_nil_r in Hfull1, Hfull2.
    pose proof (dag_run_fueled_det _ _ _ _ _ _ _ _ Hrun_ev Hfull1) as Heq1.
    injection Heq1 as -> ->.
    rewrite dag_run_false_strip in Hfull2.
    assert (Hstrip_app : strip_evictions (tr_ev ++ [ActFlush]) = tr_unb ++ [ActFlush]).
    { unfold tr_unb. generalize tr_ev. intros tr0.
      induction tr0 as [|a r IH]; simpl; [reflexivity|].
      destruct a; simpl; try rewrite IH; reflexivity. }
    rewrite Hstrip_app in Hfull2.
    destruct (dag_flush_inv_and_quiescent (PolyComparer eq_V) s_mid1 Hcs Hinv_mid1)
      as (Hinv_f1 & Hsigs_f1 & Hq1).
    destruct (dag_flush_inv_and_quiescent (PolyComparer eq_V) s_mid2 Hcs Hinv_mid2)
      as (Hinv_f2 & Hsigs_f2 & Hq2).
    exists (dag_flush (PolyComparer eq_V) s_mid2), o_mid2.
    split_and!; [exact Hfull2 | exact Houts_mid | congruence |].
    intros eid Hin.
    pose proof (init_effs_member sigs0 eid Hin) as Hdom0.
    destruct (dag_run_preserves_eff_dom _ _ _ _ _ _ _ Hr_mid1 Hdom0) as [ef_m1 Hef_m1].
    destruct (dag_run_preserves_eff_dom _ _ _ _ _ _ _ Hr_mid2 Hdom0) as [ef_m2 Hef_m2].
    destruct (Hq1 eid ef_m1 Hef_m1) as (ef_f1 & Hef_f1 & _ & Hcl_set1).
    destruct (Hq2 eid ef_m2 Hef_m2) as (ef_f2 & Hef_f2 & _ & Hcl_set2).
    destruct (Hcl_set1 Hin) as [Hcl1 Hset1].
    destruct (Hcl_set2 Hin) as [Hcl2 Hset2].
    exists ef_f1, ef_f2.
    split_and!; [exact Hef_f1 | exact Hef_f2 | exact Hcl1 | exact Hcl2 | rewrite Hsigs_mid in Hset1; congruence].
  Qed.

  (**md
  **`T10`: Converse Termination / Completeness (`unbounded_family_refines_memotable`).**
  Whenever the unbounded `'K -> Memo<'V>` program settles in `fuel_unb` steps on `tr_unb` (`dag_run_fueled fuel_unb cm false tr_unb = Some (st_unb, outs_unb)`), then for **every** finite demonic eviction schedule `tr_ev` projecting to `tr_unb` (`strip_evictions tr_ev = tr_unb`), `MemoTable` terminates at `length tr_ev` with `obs_eq` read answers and identical signal state.
  *)
  Theorem unbounded_family_refines_memotable cm sigs0 tr_unb fuel_unb st_unb outs_unb tr_ev :
    cutoff_sound cm ->
    dag_run_fueled fuel_unb cm false tr_unb (init_dag_state sigs0) = Some (st_unb, outs_unb) ->
    strip_evictions tr_ev = tr_unb ->
    exists st_ev outs_ev,
      dag_run_fueled (length tr_ev) cm true tr_ev (init_dag_state sigs0) = Some (st_ev, outs_ev) /\
      list_outcome_obs_eq outs_ev outs_unb /\
      dg_sigs st_ev = dg_sigs st_unb /\
      dag_inv cm st_ev.
  Proof.
    intros Hcs Hrun_unb Hstrip.
    destruct (dag_sigs_trace cm tr_ev
                (init_dag_state sigs0) (init_dag_state sigs0)
                Hcs (dag_inv_init cm sigs0) (dag_inv_init cm sigs0) eq_refl)
      as (st_ev & outs_ev & st2 & outs2 & Hr_ev & Hr2 & Hinv_ev & _ & Hsigs & Houts).
    rewrite dag_run_false_strip, Hstrip in Hr2.
    pose proof (dag_run_fueled_det _ _ _ _ _ _ _ _ Hr2 Hrun_unb) as Heq.
    injection Heq as <- <-.
    exists st_ev, outs_ev.
    split_and!; [exact Hr_ev | exact Houts | exact Hsigs | exact Hinv_ev].
  Qed.

  (**md
  **`T12`: Quiescent Denotational Agreement / No Lost Wakeups (`memotable_no_lost_wakeups`).**
  After any sequence of signal writes, `Get` reads, intermediate flushes, payload evictions, and key retirements ending in `ActFlush` (under either `PolyStamp` or `PolyComparer` satisfying `cutoff_sound cm`), every live `Effect` (`eid ∈ all_effects`) is `Clean` and its settled output equals the pure denotation `eff_eval eid (dg_sigs st_ev) (fun k => (rule_eval (dg_sigs st_ev) k).1)`, and every subsequent `ActGet k` returns an outcome `obs_eq` to `(rule_eval (dg_sigs st_ev) k).1`.
  *)
  Theorem memotable_no_lost_wakeups cm sigs0 tr_ev fuel_ev st_ev outs_ev :
    cutoff_sound cm ->
    dag_run_fueled fuel_ev cm true (tr_ev ++ [ActFlush]) (init_dag_state sigs0) = Some (st_ev, outs_ev) ->
    dag_inv cm st_ev /\
    (forall eid, eid ∈ all_effects ->
       exists ef,
         dg_effects st_ev !! eid = Some ef /\
         ef_fresh ef = Clean /\
         ef_settled ef =
           Some (eff_eval eid (dg_sigs st_ev) (fun k => (rule_eval (dg_sigs st_ev) k).1)).1.1) /\
    (forall k, outcome_obs_eq (dag_get_key cm k st_ev).2 (rule_eval (dg_sigs st_ev) k).1).
  Proof.
    intros Hcs Hrun_ev.
    destruct (dag_sigs_trace cm tr_ev
                (init_dag_state sigs0) (init_dag_state sigs0)
                Hcs (dag_inv_init cm sigs0) (dag_inv_init cm sigs0) eq_refl)
      as (s_mid & o_mid & s_mid2 & o_mid2 & Hr_mid & _ & Hinv_mid & _).
    assert (Hr_fl : dag_run_fueled 1 cm true [ActFlush] s_mid = Some (dag_flush cm s_mid, []))
      by reflexivity.
    pose proof (dag_run_fueled_app tr_ev [ActFlush] cm true (init_dag_state sigs0)
                  s_mid o_mid (dag_flush cm s_mid) [] Hr_mid Hr_fl) as Hfull.
    rewrite app_nil_r in Hfull.
    pose proof (dag_run_fueled_det _ _ _ _ _ _ _ _ Hrun_ev Hfull) as Heq.
    injection Heq as -> ->.
    destruct (dag_flush_inv_and_quiescent cm s_mid Hcs Hinv_mid)
      as (Hinv_f & Hsigs_f & Hq).
    split_and!; [exact Hinv_f | |].
    - intros eid Hin.
      pose proof (init_effs_member sigs0 eid Hin) as Hdom0.
      destruct (dag_run_preserves_eff_dom _ _ _ _ _ _ _ Hr_mid Hdom0) as [ef_m Hef_m].
      destruct (Hq eid ef_m Hef_m) as (ef_f & Hef_f & _ & Hcl_set).
      destruct (Hcl_set Hin) as [Hcl Hset].
      exists ef_f. rewrite Hsigs_f.
      split_and!; [exact Hef_f | exact Hcl | exact Hset].
    - intros k.
      pose proof (dag_get_key_inv_and_obs cm k (dag_flush cm s_mid) Hcs Hinv_f) as Hgk.
      destruct (dag_get_key cm k (dag_flush cm s_mid)) as [s' r'].
      exact (proj1 (proj2 (proj2 (proj2 Hgk)))).
  Qed.

End ReactiveFamilySimulation.
