# Shotgun damage model

An OpenSCCT addition, asked for by the owner on 2026-12-27. It replaces the original pellet rule
([natives2-damage.md](../native/natives2-damage.md) rule 7) and the Reloaded 4.0.4 rule used from 2026-11-07 to 0.8.172
([merc-guns.md](../equipment/merc-guns.md#reloaded-404-pellets)). Everything else about the gun is the original's.

## Why

The original traces nine pellets and counts only the strongest one. Its outer pellets are so wide that beyond close
range they miss a body, so one pellet with a random offset decides the shot, and that pellet on a forearm does 40% of the
damage. Measured on the port's hit zones, the same shot at the middle of a spy 200 uu away did 47 to 119 by the way he
faced, and a shot 20 uu off at 450 uu did 0 to 119.

## Rules

1. Nine pellets in a fixed pattern: the centre, four at half the spread up, down, right and left, four on the diagonals
   at the full spread. Standing still, the spread is 4.5% of the range (20 uu at 450 uu). Moving opens it evenly with
   the gun's accuracy value (merc-rifle.md rule 13), to 11% at a full run. The pattern stays on the aim, and no part of
   it is random.
2. Each pellet does 20 points up close. The pellets that hit one body add up, at most the strongest six.
3. Zones: head 1.5, arms, hands and feet 0.85, everything else 1. They count for each pellet, before the sum.
4. Distance: full to 450 uu, then falling evenly to 35% at 950 uu and 10% at 1300 uu. There are no steps.
5. The sum is rounded once. The controller gets it without a pill, so zones never count twice.

Five pellets on the trunk within 450 uu kill a healthy player. A shot at the middle of a body always lands enough from
450 uu standing still and from 200 uu at a full run. A running merc does 54 to 77 from 450 uu.
Cover takes away the pellets it stops and no more.

The numbers are in `ShotgunDamage`. `ShotgunConsistencyTests` measures them on the hit zones, from all sides.
