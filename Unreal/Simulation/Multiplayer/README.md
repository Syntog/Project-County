# Multiplayer checks for Mil Caminos

## Two PCs on the same private network

1. Put the same complete `Play Windows` folder on each PC and close the game. Double-click `Check Multiplayer.cmd` on both. The game launcher verifies its files and uses the bundled Windows simulation runtime.
2. Choose **1** on the host. If several addresses appear, select the adapter connected to the network shared by the two PCs. Leave the window open.
3. Within five minutes, choose **2** on the other PC. Enter the host's displayed address and port together, such as `192.168.1.8:52170`. The port changes each run.
4. Wait for **PASS** on **both** screens. The host also verifies its save after the guest leaves. Press Enter to finish. Each PC saves a short report in `%LOCALAPPDATA%\Mil Caminos\Network checks`.

Use a trusted private network. The test host listens on one selected private IPv4 address and accepts one check peer. This is a game session without user authentication. Leave firewall protections in place and do not forward ports. If the check fails, confirm both machines have the same build, the selected address is reachable on the shared network, and local network policy permits the connection. Restart the host before retrying and use its new port.

## One PC

Choose **3** to run both roles as separate processes on loopback. This checks the packaged simulation without testing another PC's network connection. No input or external connection is needed after choosing this option.

For an unattended release check from PowerShell in `Play Windows`, run the following with a new empty scratch directory.

```powershell
$scratch = Join-Path $env:TEMP ("CountyLAN-" + [guid]::NewGuid().ToString("N"))
$run = Start-Process -FilePath .\MilCaminos.exe -WindowStyle Hidden -Wait -PassThru `
    -ArgumentList ('--lan-test "' + $scratch + '"')
Get-Content -LiteralPath (Join-Path $scratch 'test.log')
if ($run.ExitCode -ne 0) { throw 'Packaged multiplayer check failed.' }
```

The automated launcher verifies a fresh private installation and requires both role results. The installation and test log stay in the scratch directory for inspection. This mode cannot bind or connect beyond loopback.

## What a pass covers

The test drives the packaged simulation directly, without a rendering window. The host starts Cedar Works. The guest joins from a different local county, receives the starter economy, and checks that private saves and review tools are protected. The guest builds a road, the host adds jobs, and two guest terrain edits confirm the host clock reached the guest and paused. The guest returns to its private county, and the host saves and reloads the shared county. Each role uses a disposable profile and save folder. Check sessions use a separate version handshake and cannot enter ordinary game sessions.

For additional coverage of the file transport used by the Unreal client, run this after building the simulation from the `Unreal` folder.

```powershell
dotnet run --project Simulation/Multiplayer -c Release -- Local/Simulation/CountyHost.exe --regional
```

This separate loopback regression checks the native client's order and frame format, municipal ownership through a reconnect, loss of the host, private county recovery and a populated regional map.
