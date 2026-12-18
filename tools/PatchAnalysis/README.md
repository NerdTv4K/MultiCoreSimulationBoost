# Inspect third-party AI patches during loading

This developer tool logs candidate lock scopes before the normal compatibility checks. It never modifies the compatibility tables, starts workers or applies a suggested lock. Normal builds exclude these files.

## Run a report

Use the normal mod build prerequisites. From the repository root, enable the extra code for a local build.

```powershell
dotnet build mod -c Release -p:PatchReport=true -p:SteamLibrary="D:\SteamLibrary\steamapps"
```

Load a city with this build. Search `output_log.txt` for `[Watki] PatchReport`. Without additional launch arguments, the tool can inspect postfix bodies and will report missing evidence for transpilers.

For a separate capture experiment, start a fresh process with `-watkiObserveTranspilers`. This temporarily patches a private instruction-processing callback in one specific CitiesHarmony build. It checks the module ID, signature, fields and existing owners first. Other Harmony versions skip capture. The observer is removed before reporting and cleaned up on disable. Capture covers the first loading session only. Start a fresh process to repeat.

The observer never replays a transpiler. It snapshots materialized lists and arrays around the original invocation. Missing input, lazy sequences, methods built before observation and conflicting rebuilds all cause fallback. A supported API for observing the normal transformation would be preferable to depending on Harmony internals.

## Read the log

Each candidate shows the target AI, callback key, suggested scope and reason. Directly observed field accesses and risks are included when a method body was inspected. An empty list cannot establish safety, especially for a rejected callback.

| Suggestion | What to review |
| --- | --- |
| HostDefault | Keep the scheduler's current handling. Check the reason or the other sites sharing this callback. |
| NoExtraLock | The recognized change adds no observed shared write. Keep the existing synchronization. |
| GuardHelper | Check that the proposed helper can be intercepted and that all conflicting accesses share the same lock. |
| GuardPostfix | Check ordering, exception cleanup and the host's lock ownership for the postfix. |

The scan covers postfixes and transpilers on vehicle, citizen and building AI methods named `SimulationStep`, `SimulationStepActive` or `GetColor`. It skips owners and entries already covered by the main compatibility tables. Other special cases in the scheduler still apply. The number of suggestions can differ from the number of actual blockers.

The analyzer indexes all registrations of a callback key before reporting. Mixed roles, duplicate targets or conflicting decisions veto the group. It follows direct static calls within one module, checks static initializers without executing them and rejects unknown calls, recursive paths, synchronization, escaped addresses and unrecognized edits. Work is bounded to six call edges, 32 visited methods per walk, 16 captures per target/callback pair and 300,000 retained instruction slots per load.

The patterns assume valid managed IL, cooperative mods and stable prefab metadata. A readonly array reference can have mutable elements. Configuration reads still require synchronization with writers. Reflection from unrelated methods, native detours, runtime patch changes, helper inlining and changes in control flow caused by new threshold values need human review. The report is advisory.

## Run the offline fixtures

Use Windows, 64-bit Python 3, the .NET Framework compiler, a local CS1 install and CitiesHarmony from the Workshop. No save or running game is required. The runner compiles into a temporary directory and runs the test program inside the game's Mono runtime.

```powershell
python tools/PatchAnalysis/tests/run.py "D:\SteamLibrary\steamapps"
python tools/PatchAnalysis/tests/run.py "D:\SteamLibrary\steamapps" --expanded "D:\local-fixtures\expanded"
```

The optional expanded directory supplies matching local copies of `Assembly-CSharp.dll` and `ICities.dll`. Fixtures cover both successful and rejected classifications, shared callbacks, lazy inputs, repeated observations and observer cleanup. The observer test reports a skip on an unsupported Harmony version.
