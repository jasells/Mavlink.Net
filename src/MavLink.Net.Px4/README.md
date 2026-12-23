# MavLink.Net.Px4

<img src="https://dev.azure.com/xdevapps/MavLink.Net/_apis/git/repositories/CodeGenerator.Task/items?path=/src/Designer-mav-dark.png&versionDescriptor.versionType=commit&versionDescriptor.version=de171a197c0646ae70a9bb1db6a68b5105c93db6&api-version=7.0" alt="MavLink.Net" width="200" height="200" align="left">

Latest release: [![NuGet stable](https://img.shields.io/nuget/v/MavLink.Net.Px4)](https://www.nuget.org/packages/MavLink.Net.Px4)

Latest build: [![NuGet pre-release](https://img.shields.io/nuget/vpre/MavLink.Net.Px4)](https://www.nuget.org/packages/MavLink.Net.Px4)

Alpha builds: [Mavlink.Net feed](https://dev.azure.com/xdevapps/MavLink.Net/_artifacts/feed/Mavlink.Net/NuGet/MavLink.Net.Px4)
(NuGet source `https://pkgs.dev.azure.com/xdevapps/MavLink.Net/_packaging/Mavlink.Net/nuget/v3/index.json`)

Build status: [![Build status](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/164?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=164&branchName=master-dev) [ReleasePipeline](https://xdevapps.visualstudio.com/MavLink.Net/_release?_a=deployments&view=mine&definitionId=1)

Tests: [![PR validation](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/155?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155&branchName=master-dev) [![Tests](https://img.shields.io/azure-devops/tests/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155) [![Coverage](https://img.shields.io/azure-devops/coverage/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155)

Source [repo](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net) · GitHub [mirror](https://github.com/jasells/Mavlink.Net)

PX4 support for [MavLink.Net](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net): `Px4Controller`, a `MavController` that sets and names PX4
flight modes. Part of the MavLink.Net packages; `dotnet add package MavLink.Net` adds them all.

- `SetModeAsync(Px4Mode)`, with PX4 mode names (e.g. `AUTO.MISSION`) in `DescribeMode`.
- The `Px4CustomMode` tables, extensible for custom firmware with `RegisterMainMode`/`RegisterSubMode`.
- `SendSetCustomModeAsync`, the DO_SET_MODE extension, on any `MavCommander`.
- The `development` dialect PX4 uses (from MavLink.Net.Dialects.Development), registered when the
  controller is constructed.

```csharp
await using var mav = new Px4Controller(localPort: 18570);

if (await mav.StartAsync(cancellationToken))
{
    await mav.SetModeAsync(Px4Mode.Position, cancellationToken: cancellationToken);
    await mav.ArmAsync(true, cancellationToken: cancellationToken);

    using var modes = mav.HeartbeatRx.Subscribe(m => Console.WriteLine(mav.DescribeMode(m.Payload)));
}
```

**Baseline: PX4 v1.12.** The mode tables match PX4 v1.12's `px4_custom_mode.h`. PX4 only ever adds
modes, so newer firmware works; modes added after v1.12 show as `UNKNOWN(n)` until you name them with
`Px4CustomMode.RegisterMainMode`/`RegisterSubMode`, the same way custom firmware names its own.

See the [MavLink.Net.Core documentation](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net?path=/src/MavLink.Net/ReadMe.md) for the controller, streams, parameters, missions,
disposal and error handling.
