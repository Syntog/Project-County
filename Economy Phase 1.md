# Economy Phase 1 — food and housing

This prototype deliberately uses one food production chain and one retail chain.
The existing Factory and Factory plaza are food processors at two capacities; Grocery
is the commercial establishment, with its own shared procedural model. All three
use existing road-access, property collision, save and multiplayer placement paths.

- Each connected road component is a temporary market; its installed city homes (street and in-city rural homes)
  are counted in bulk as occupied households.
- A processor imports raw inputs, sells against a baseline external contract
  (80% capacity), and can sell packaged food locally to groceries. Local sales
  add production where spare capacity exists; they replace exports at capacity.
- Grocery sales are shared by stores in the component, capped by shelf/worker
  capacity. Local processor output supplies this demand first, then external
  imports supply the rest. Both sides account for the same wholesale units.
- Monthly revenue, payroll, inputs and overhead determine a run-rate profit and
  limit operating jobs. Each prospective household represents 1.25 workers and
  must afford a placeholder $900 rent on 30% of expected earnings.
- City growth in procedurally generated worlds and automatic settlements has a
  finite demand ceiling. Player founding still grants three seed homes, and
  legacy classic-map layout labs retain their free-growth behavior.
- Workplace types and residential units are the persistent inputs. The market
  is reconstructed deterministically after load; no new per-citizen records.
- Farm job profiles, independent rural property growth and purchases outside municipal limits are still legacy systems.

## Out of scope / next
No timed bank transactions, actual employee assignments, income cohorts by class,
inventory storage, freight, farm production/inputs, budgets, taxes, variable
prices, vacancy simulation, downsizing or store operating cash yet. The external
market is a deliberately explicit placeholder, not a simulated neighboring city.
The connected-road market is not yet spatially partitioned by commuting distance;
the existing employer reach still limits the physical housing search. There is
no 5–10 million resident performance claim yet. A market snapshot is rebuilt on
relevant topology or housing changes; future work should use incremental
regional market buckets and scheduled worker jobs rather than full rebuilds.

## Verification
The Windows player was recompiled against the Unity 6000.2.6f2 standalone Mono
references and the rebuilt managed game assembly installed into the unchanged
base Windows package (no scenes, shaders or imported resources changed). The
Unity editor's license client could not initialize, so a full editor export and
graphical testing were unavailable. The actual rebuilt Windows player exited
successfully with -batchmode -nographics -economySmoke: it verified job-derived
housing demand, import fallback, local sale balance, a grocery with no customers,
save/reload, a generated player-founded city with no jobs, and both building meshes.
The connected fixture stabilized at 28/28 homes with 2 grocery jobs and 1,680
local food units per simulated month.

## Integration with City roads V1.2
Phase 1 was reapplied to the remote main snapshot 5ccee1e instead of replacing
the newer street-development work. Job-supported household demand now controls
neighborhood forecasts and permit limits for procedural cities as well as
automatic settlements. The existing street coordination, subdivision stages,
construction reservations, and housing suitability checks are retained.
The combined Windows managed assembly was rebuilt against the same Unity
player references and installed into the current main Windows package.
Headless economy smoke passed again (28/28 homes, two grocery jobs, 1,680 local
food units/month), including generated-city neighborhood demand checks.
A full editor export, graphical review, and the extended road replay suite have
not been verified in this environment.
