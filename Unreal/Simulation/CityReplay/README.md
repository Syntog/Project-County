# City growth replay

Run the planner checks from the repository root with the .NET 10 SDK. They regenerate maps in memory and print progress to the console. No existing saves or game window are required.

~~~powershell
dotnet run -c Release --project Unreal/Simulation/CityReplay -- -all
~~~

| Option | Coverage |
| --- | --- |
| No arguments | Original Harrell, Barneveld and Highland Park sites, with 180, 400 and 400 growth reviews respectively. |
| -economy | Two economic scenarios on the current portable maps. Checks employer-driven growth, lot ownership and river clearance. |
| -all | The three original growth checks followed by the two portable economic scenarios. |
| -harrell, -barneveld, -highland | Individual frame-budget runs of 180, 300 or 800 reviews. |
| -long | Barneveld over 800 reviews. |
| -neighborhoods | Original neighborhood development test. |
| -groveton, -franklinville | Strict cross-runtime checks using the original Unity pins. Currently fail during setup due to map differences. |

Add `-growthTrace` for detailed planning decisions. A failed assertion returns exit code 1. An invalid option returns 2.

## Economic site differences

Both economic scenarios retain the original world codes and growth assertions. The portable generator returns a different street number and settlement at the Groveton coordinates. The portable check requires Winter Haven and road 799. The original check requires road 801.

At the Franklinville coordinates the factory lacks sufficient frontage. The portable check uses a fixed site 7.9 metres from the old location in the settlement now named Milwaukee. It retains the same river reference point, 320 reviews and access checks. Both portable checks use fixed positions so unexpected changes remain visible.

The historical demand switch and test-only checks compile into this separate executable. The shipping simulation uses current economic rules.
