# MavLink.Net.ArduPilot

<img src="https://dev.azure.com/xdevapps/MavLink.Net/_apis/git/repositories/CodeGenerator.Task/items?path=/src/Designer-mav-dark.png&versionDescriptor.versionType=commit&versionDescriptor.version=de171a197c0646ae70a9bb1db6a68b5105c93db6&api-version=7.0" alt="MavLink.Net" width="200" height="200" align="left">

Latest release: [![NuGet stable](https://img.shields.io/nuget/v/MavLink.Net.ArduPilot)](https://www.nuget.org/packages/MavLink.Net.ArduPilot)

Latest build: [![NuGet pre-release](https://img.shields.io/nuget/vpre/MavLink.Net.ArduPilot)](https://www.nuget.org/packages/MavLink.Net.ArduPilot)

Alpha builds: [Mavlink.Net feed](https://dev.azure.com/xdevapps/MavLink.Net/_artifacts/feed/Mavlink.Net/NuGet/MavLink.Net.ArduPilot)
(NuGet source `https://pkgs.dev.azure.com/xdevapps/MavLink.Net/_packaging/Mavlink.Net/nuget/v3/index.json`)

Build status: [![Build status](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/164?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=164&branchName=master-dev) [ReleasePipeline](https://xdevapps.visualstudio.com/MavLink.Net/_release?_a=deployments&view=mine&definitionId=1)

Tests: [![PR validation](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/155?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155&branchName=master-dev) [![Tests](https://img.shields.io/azure-devops/tests/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155) [![Coverage](https://img.shields.io/azure-devops/coverage/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155)

Source [repo](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net) · GitHub [mirror](https://github.com/jasells/Mavlink.Net)

ArduPilot support for [MavLink.Net](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net): `ArduPilotController`, a `MavController` that sets and
names ArduPilot flight modes. Part of the MavLink.Net packages; `dotnet add package MavLink.Net` adds
them all.

- `SetModeAsync` for Copter, Plane, Rover, Sub and Tracker modes, and per-firmware mode names in
  `DescribeMode` (the firmware is inferred from the vehicle type).
- `ArduPilotMission`: `WithHome`/`WithoutHome` to add or strip ArduPilot's home slot (mission item 0).
- The `ardupilotmega` dialect and the five non-core files it includes (uAvionix, icarous, loweheiser,
  cubepilot, csAirLink), each in its own namespace, registered when the controller is constructed.

```csharp
using Apm = MavLink.Net.Dialects.Ardupilotmega;

await using var mav = new ArduPilotController();   // port 14550, ArduPilot SITL's GCS port

if (await mav.StartAsync(cancellationToken))
{
    await mav.SetModeAsync(Apm.COPTER_MODE.GUIDED, cancellationToken: cancellationToken);
    await mav.ArmAsync(true, cancellationToken: cancellationToken);
}
```

**Baseline: `ardupilotmega.xml` at the pinned mavlink commit.** ArduPilot publishes its mode numbers in
the dialect XML (`COPTER_MODE`, `PLANE_MODE`, `ROVER_MODE`, `SUB_MODE`, `TRACKER_MODE`), so the mode
tables are generated with the dialect; nothing is hand-maintained.

`ardupilotmega` defines its own `MAV_CMD`, so importing both `MavLink.Net.Dialects.Common` and
`MavLink.Net.Dialects.Ardupilotmega` makes `MAV_CMD` ambiguous. Import one and alias the other, as above.

See the [MavLink.Net.Core documentation](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net?path=/src/MavLink.Net/ReadMe.md) for the controller, streams, parameters, missions,
disposal and error handling.
