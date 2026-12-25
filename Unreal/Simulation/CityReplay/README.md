# City growth replay

Run the planner checks from the repository root with the .NET 10 SDK. They regenerate maps in memory and print progress to the console. No existing saves or game window are required.

~~~powershell
dotnet run -c Release --project Unreal/Simulation/CityReplay -- -all
~~~

| Option | Coverage |
| --- | --- |
| No arguments | Original Harrell, Barneveld and Highland Park sites, with 180, 400 and 400 growth reviews respectively. |
| -economy | Groveton on road 801 and Franklinville at the original factory location. Checks employer-driven growth, lot ownership and river clearance. |
| -survey | Reopens a pre-fix Unreal survey and the corrected survey for the same PCW code. Tests re-saving and resolving the guest's map. |
| -all | All three city growth captures, both original economic scenarios and survey compatibility. |
| -harrell, -barneveld, -highland | Individual frame-budget runs of 180, 300 or 800 reviews. |
| -long | Barneveld over 800 reviews. |
| -neighborhoods | Original neighborhood development test. |
| -groveton, -franklinville | Individual strict cross-runtime checks using the original Unity pins. |

Add `-growthTrace` for detailed planning decisions. A failed assertion returns exit code 1. An invalid option returns 2.

## Settlement compatibility

The Unity Windows player kept intermediate values in wider registers while computing regional suitability. Rounding after every operation changed some integer scores on .NET. A different winner in one survey cell could shift later settlement names and road numbers. The Unreal simulation preserves the original float coefficients and rounding points in the regional survey. Both economic tests use the captured coordinates and original growth assertions.

New games and imported Unity saves use the corrected survey. Earlier Unreal saves keep their original settlement list, including after another save or a multiplayer join. Players need matching versions of the Unreal game. A PCW code alone recreates the corrected survey. Keep the save file when sharing an older world.

The historical demand switch and test-only checks compile into this separate executable. The shipping simulation uses current economic rules.
