# Issue: Remote aircraft bounce on the ground and hop at takeoff and landing (SimConnect sims)

## Problem

In MSFS 2024 at LOWI, some remote aircraft bounced on the ground instead of standing still or taxiing smoothly. These were FSLTL substitutes, for example `737-800 PAX BW HD` → `FSLTL_B738_RYR` and `TFDi Design MD-11F GE` → `FSLTL_FSPXAI_MD11_FDX`.

- **Workaround:** an Adjust Height of +5 cm or +50 cm stops the bounce. The aircraft then floats slightly above the ground.
- **Size mismatch:** when the substitute is much larger or smaller than the sender's aircraft (TBM 930 shown as an A380, an AS-33 glider shown for a TBM), the remote aircraft also hops at lift-off and touchdown.

## Cause

1. **Two controllers for the height on the ground.** Since #228, JoinFS hands the ground to the simulator (`OnGround` in the AI position update). The simulator settles the model on its own contact points. At the same time, JoinFS's steering kept driving the height towards `local ground + STATIC CG TO GROUND`. On MSFS 2020/2024 it hard-reset the aircraft once the height error passed 0.2 m. Some AI models have contact points that don't match their `static_cg_height`. For those, the simulator and JoinFS pulled against each other. The result was a reset → sink → push-up loop, seen as a bounce.

   Any non-zero Adjust Height turns the handover off, which is why +5 cm already helped.
2. **Size mismatch at takeoff and landing.** Near the ground, the shown height was the sender's altitude, corrected only for the difference between the two sceneries. A large substitute for a small aircraft was therefore placed with its wheels below the ground at lift-off and touchdown. A small substitute for a large aircraft floated above the ground. Each time the aircraft switched between airborne and on-ground, the height jumped.

## Fix

- **One owner for the height on the ground.** While the simulator settles the aircraft, JoinFS steers only position and heading:
  - no height correction;
  - no vertical velocity;
  - no height-based reset;
  - pitch and bank come from the simulator.

  A horizontal error over 50 m still resets the aircraft (spawn, teleport). This applies to FSX, P3D, MSFS 2020 and MSFS 2024. X-Plane is unchanged.
- **Wheel-height matching.** Close to the ground, the shown height is based on the sender's height of the wheels above the ground, not on the sender's altitude:

  `local ground + local STATIC CG TO GROUND + (sender height above ground − sender STATIC CG TO GROUND)`

  - **Below 50 m above ground:** the wheel heights match exactly, whatever the size of the substitute.
  - **Between 50 m and 150 m:** the shown height fades back to the sender's altitude.
  - **Fallback:** if the sender sends no usable CG height (older clients, below 5 cm, above 20 m), the old behaviour applies.

## Test

- **MSFS 2024, LOWI, Adjust Height Off:** an FSLTL B738 and an FSLTL MD-11 stand and taxi without bouncing. This was confirmed with an AS-33 substitute.
- **TBM 930 sender shown as an A380, and as a glider:** check lift-off and touchdown for hops.
- **P3D / FSX:** standing and taxiing traffic is no worse than before.

---

# Release note (pre-release v26.8-GroundHeightbeta)

**Pre-release for testing** of a ground-height fix for remote aircraft in FSX, P3D, MSFS 2020 and MSFS 2024. It is based on JoinFS v26.8 (`tuduce/JoinFS` main), branch `fix/ground-height-steep-airports`. The program still reports itself as version 26.8.0. X-Plane builds are included but have no changes in behaviour.

## Bug Fixes

- **No more bouncing on the ground.** Some remote aircraft, especially FSLTL AI substitutes, bounced while standing or taxiing, because JoinFS and the simulator both tried to set their height. The simulator now owns the height on the ground, and JoinFS steers only position and heading. Pitch and bank come from the simulator, so a substitute rests at its own attitude. The Adjust Height workaround (+5 cm / +50 cm) is no longer needed for this. Set it back to **Off** to test.
- **No more hops at takeoff and landing when the substitute differs in size.** Near the ground, JoinFS now matches the height of the wheels instead of the altitude. An A380 shown for a TBM, or a glider shown for an airliner, touches down and lifts off with its own wheels on the ground. Between 50 m and 150 m above ground, the shown height fades back to the sender's altitude.

## Please report

- any aircraft that still bounces or hops, with the sim, the sender's aircraft, the substituted model and the airport;
- whether Adjust Height values you set earlier are still needed.
