# Changelog

## 1.3.1 TEST (10 December 2026)

- Fixed animations: fire, smoke, rain, lightning, walking people and animals, animated buildings.
  What happened: the mod evens out the pace of the simulation ("smooth pace"), but we had not matched the pace of the animations to it. The game kept calculating the animation speed from its own clock and got it wrong.
  Before: in our test (x1, about 60 FPS) animations ran 5.4 times too fast. Flames and smoke disappeared almost at once (over 4 times fewer particles), so fire could be hardly visible. The same wrong speed moved people's legs.
  Now: animations follow the pace of the simulation. Checked on a burning building in a 1.4M city: animation speed 1.00, and as many flames and as much smoke as without the mod. Smooth pace stays on.
- Water and blinking lights now use the same corrected clock too, as does the time passed to other mods.
- Thanks to wtost for the report!

## 1.3.0 TEST (10 December 2026)

- Compatible with TM:PE (Traffic Manager: President Edition 11.9.4). Please report any errors with it (CPU, mod list, output_log.txt) in the comments or on Discord.
- Much faster with TM:PE. Problem: with TM:PE the simulation ran slower. Cause: TM:PE calculates routes more precisely than the game, so in big cities new routes arrived faster than they could be calculated and piled up. Fix: the mod now runs TM:PE's own route calculation about 30% faster (less copying, no repeated work). TM:PE's settings and rules are not changed. Checked on a 1.4M city: we calculated 2056 routes both ways with the game paused, 2053 were identical (99.85%).
  Before: x3 at 65-75%, up to ~900 routes waiting in each thread's queue.
  Now: x3 usually at 75-90%, the queue empties by itself (short dips when thousands of new routes appear at once).
  With an unknown TM:PE version, or if anything goes wrong, TM:PE's original calculation is used.
- Less waiting between threads with TM:PE: its vehicle position update no longer blocks other threads.
- Speed returns faster after a slowdown. Cause: the "smooth pace" clock misread how much time the simulation had to spare. Return after a dip: ~48 s -> ~18 s.
- A short hitch no longer slows the city down for several seconds: the pace drops only after 1.5 s of continuous slowdown.
- Cars waiting to leave buildings use less CPU: the vehicle that blocked the way last time is checked first.
