# Modern synchronization

OpenSCCT additions, estimated design. The decoded rules remain in move-protocol.md and proxy-pawns.md.

## Rules

1. Both rate presets use per-connection budgets. Gameplay simulation is fixed at 60 Hz.
2. A pawn snapshot is explicit evidence for that pawn at its source server tick. Silence or another actor's packet
   is not evidence of unchanged movement. Reject stale states before updating the latest authoritative values.
3. Presentation time is monotonic within a session. Adapt the buffer between two and ten simulation ticks from
   observed packet lateness; change playback speed rather than jumping time. Extrapolate at most six ticks.
   Display time itself never passes the newest server tick by more than that.
4. Pose records carry a server tick and reset identity. Complete channel records initialize a newly relevant pawn;
   channel changes are ordered and reliable, while phase samples and transforms may supersede older samples.
   A bounded authored-transition journal preserves successive plays and clears within a tick. A completed-tick
   phase sample wins over an intermediate descriptor at the same tick, regardless of arrival order.
   Remote presentation must not execute damage, interactions, root-motion physics or gameplay animation notifies.
   Snapshots include four preceding phase ticks. Linear playback is reconstructed; deviations, rate changes, blends
   and revision boundaries are encoded explicitly. A newer transform alone does not prove that display time has
   resolved clip descriptors or animation samples.
   Cooperative readiness and grab/termination eligibility share this timeline; proxy presentation cannot depend
   on executing native gameplay actions to reconstruct those flags. Repeated host-tick phases, shared locomotion
   cycles and common descriptor scalars have compact encodings without dropping required transitions.
   Reliable body-state keys preserve stance, physics, visibility, attachment and paired-reference boundaries between movement
   snapshots. Their sequence detects missing state; older timestamped keys fill the bounded motion history without
   moving its newest receive reference backward. Buffered actor codes resolve again when late actors become known.
   Remote proxies withhold legacy properties already represented by this presentation timeline.
5. Owner movement history holds 256 ticks, reserving four command slots per tick for physics splits. More splits
   or an unacknowledged input older than that window requests a clean reset. Commands include an explicit input
   tick; pre-controls, physics and post-controls share its clock. Commands and acknowledgements identify the same simulated input.
   Device touch, bump, trigger and attachment callbacks caused by a command use the outermost authoritative world
   clock, then restore the command clock. Device queues and latent deadlines are consumed by world ticks, not owner
   input ticks. Otherwise a client that loads five seconds after the server schedules Aquarius's four-second door
   release in the past: the release fires during opening and is ignored, leaving the door open. Pawn/controller
   movement callbacks and prediction replay retain their input clock.
   Actor spawn initialization, damage delivery, spy-mark timestamps, healing-station reuse and terminal hack
   accounting also use world time. Their ages, expiry and elapsed progress are consumed by world ticks. Scope
   these effects narrowly: interaction callbacks that also advance owner movement must retain the input clock.
   Anchor a lifetime's input ticks to the host clock with a two-tick playout cushion. Ordinary arrival jitter must
   not turn constant input into alternating zero/two-step authority poses. Outage catch-up remains bounded.
   Afterwards the server measures how late the newest input of each batch arrives. It plays input two ticks after 95 in
   100 batches have come, moves an input clock that is too late a tick at a time and one that is too early at once.
   Input more than 40 ticks late is not waited for: the pawn runs without input, and the movement of the input whose
   time that took is dropped on arrival. Its controls and actions still run in order.
   A new lifetime is granted once a second, four at once after a quiet time, and brings no simulation time with it.
   Reported places, velocities, speed flags, traversal points and reposition targets are bounded by what an honest
   owner can report (docs/NETCODE.md, "What the server takes on the owner's word").
   Reconciliation restores authoritative movement and replays remaining inputs with presentation and network
   effects suppressed. Reset identities separate possession, respawn and forced reinitialization.
   Routine native mirrored-state acknowledgements do not reset the command sequence. An owner reset identifies
   the pawn lifetime explicitly; stale commands for another possession cannot enter the new simulation.
   Acknowledgements also report buffered receipt separately from processed input. Redundant sends rotate through
   missing inputs around the oldest gap instead of waiting a round trip to advance a fixed recovery prefix or
   cycling through all newer inputs after an outage. Controls retain before-step
   and completed-step reliable fences: animation-end actions are flushed before the tick is sealed and execute
   after its physics. Multiple commands in one tick retain their individual boundaries.
   Recorded collision inputs include other pawn cylinders and moving-base poses. Temporarily stage these for each
   replay step, carry the owner through base translation/rotation, and restore live actors before current contacts
   are reconciled. Bump, attach and detach gameplay callbacks cannot repeat during replay. Corrections include the
   authoritative base pose so placement can be reconstructed in the acknowledged input's base coordinates.
   Actions authored externally on an owned pawn use a reliable ordered owner stream keyed by pawn, movement epoch,
   source tick and sequence. Scope the originating owner across pre-controls, physics and post-controls, so its
   predicted actions are not echoed while partner actions still arrive. Older correction context cannot overwrite
   a newer received authoritative action.
   Dead pawns advance on the authority's world clock. Do not record untransmitted owner heartbeats while they wait
   through their death sequence; a new possession starts a fresh command lifetime.
   Completed rounds also stop modern owner commands and authority command processing. A dead player may have
   been silent longer than the input-history window; the results state's original zero-acceleration move must not
   reopen that old stream and trigger a live-input timeline rejection. Bodies continue braking/falling on their
   world clocks, pending completion fences and acknowledgements remain available, and new round possession resets
   the bounded command history. This does not relax validation during an active round.
6. A teleport clears interpolation and rewind history. A reset cannot be interpolated into an earlier lifetime.
7. Hit rewind defaults to 200 ms for the network plus 100 to 167 ms of presentation delay (`lag-compensation.md`). Invalid or future view times cannot select a historical pose. The recorded
   history and the configured ceiling bound valid rewinds.
8. Simulated links can vary by directed endpoint pair. Burst loss and asymmetric conditions are deterministic,
   use the injected clock and seeded random stream, and preserve the existing symmetric profile semantics.
   The transit pool is reserved before stepping and bounded; exhaustion drops and counts datagrams deterministically.

9. A simulated link may have a rate and a queue in each direction. One end may have a common upload limit. A datagram
   that finds the queue full is dropped and counted.

## Send rate and shares

Intentional OpenSCCT deviations from the decoded net speed law (settings.md rule 3a). Stock keeps that law.

1. Each connection's rate follows its own link. Two signs lower it: the best round trip of 200 ms stays 40 ms plus
   the link's own jitter above the lowest of ten seconds twice in a row. The same holds when loss averaged over 240 packets is 10 % above the usual loss.
2. A cut goes to 50 to 85 % of what was delivered. The rate then grows 15 % every 200 ms. It grows 2 % near the rate that
   caused trouble in the last five seconds.
3. Silence of more than 200 ms and the acknowledgements right after it say nothing about the link.
4. When two cuts change nothing, the sign has another cause. It becomes the new normal and the rate returns.
5. While map actors wait, a quarter of the budget is theirs. Pawn traffic may use all of it otherwise.
6. Map actors are sent in order of update priority, time waiting, distance and view. Ties break by a fixed order, so
   equal input gives equal packets. Waiting raises the order without limit. Nobody waits forever.
7. A viewer whose budget keeps running out gets pawns at 30, 15 or 10 Hz: near or near the middle of the view, on
   screen, out of sight. The on-screen spacing stays within the display delay. Those pawns are always drawn
   between two snapshots and hit registration sees the pose the shooter saw.
8. A host's total upload is shared so that small needs are met first and the rest is split evenly.
9. A server that stood still sends at most 100 ms worth of budget at once.
10. On a very slow link (below 16 KB/s with a short budget) frames share packets, at least one every 50 ms.
11. Lost reliable bunches go again even over budget, one packet's worth a frame. New calls may overspend the
    budget by a tenth of a second. What they wait behind must not stand back for it. Beyond that they wait in
    order at the sender and get at most half of the budget.

## Acceptance

Test 100, 150 and 200 ms RTT with jitter, loss, duplication and reordering, plus 300 ms stress and outages.
Compare poses and transforms at their source time, not simultaneous positions from machines at different times.
Check spawn/relevancy during traversal, root motion, paired actions, multiple changes in one receive pass, stale
data after resets, idle and menu corrections, moving bases, packet limits and allocations. Rendered verification
is required in addition to simulation assertions; record skipped or unavailable checks explicitly.
