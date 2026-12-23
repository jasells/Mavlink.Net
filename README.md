# MavLink.Net

<img src="https://dev.azure.com/xdevapps/MavLink.Net/_apis/git/repositories/CodeGenerator.Task/items?path=/src/Designer-mav-dark.png&versionDescriptor.versionType=commit&versionDescriptor.version=de171a197c0646ae70a9bb1db6a68b5105c93db6&api-version=7.0" alt="MavLink.Net" width="200" height="200" align="left">

Latest release: [![NuGet stable](https://img.shields.io/nuget/v/MavLink.Net)](https://www.nuget.org/packages/MavLink.Net)

Latest build: [![NuGet pre-release](https://img.shields.io/nuget/vpre/MavLink.Net)](https://www.nuget.org/packages/MavLink.Net)

Alpha builds: [Mavlink.Net feed](https://dev.azure.com/xdevapps/MavLink.Net/_artifacts/feed/Mavlink.Net)
(NuGet source `https://pkgs.dev.azure.com/xdevapps/MavLink.Net/_packaging/Mavlink.Net/nuget/v3/index.json`)

Build status: [![Build status](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/164?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=164&branchName=master-dev) [ReleasePipeline](https://xdevapps.visualstudio.com/MavLink.Net/_release?_a=deployments&view=mine&definitionId=1)

Tests: [![PR validation](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/155?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155&branchName=master-dev) [![Tests](https://img.shields.io/azure-devops/tests/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155) [![Coverage](https://img.shields.io/azure-devops/coverage/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155)

Source [repo](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net) · GitHub [mirror](https://github.com/jasells/Mavlink.Net)

MAVLink v2 for .NET: zero-allocation message encoding and decoding, a UDP transport whose messages are
Reactive Extensions (Rx) streams, and high-level command, parameter and mission helpers for PX4 and
ArduPilot vehicles. Every dialect is generated from the upstream MAVLink XML by
[MavLink.Net.CodeGen](https://dev.azure.com/xdevapps/MavLink.Net/_git/CodeGenerator.Task?path=/src/MavLink.Net.CodeGen/README.md&amp;_a=preview), which you can
also use to generate your own dialects.

```
dotnet add package MavLink.Net
```

`MavLink.Net` is a roll-up: it adds every package below at the same version. Reference the individual
packages instead to take only what you need.

## Packages

| Package | Contents |
|---|---|
| [MavLink.Net.Core](https://www.nuget.org/packages/MavLink.Net.Core) | Frame reader/writer, `MavlinkRegistry`, the Rx UDP transport (`BroadcastListener`), `MavCommander` and `MavController` (discovery, commands, parameters, missions), and the `minimal`, `standard` and `common` dialects. |
| [MavLink.Net.Dialects.Development](https://www.nuget.org/packages/MavLink.Net.Dialects.Development) | The `development.xml` dialect: messages and commands proposed for `common.xml`. Used by PX4. |
| [MavLink.Net.Px4](https://www.nuget.org/packages/MavLink.Net.Px4) | `Px4Controller`: PX4 flight modes, mode names and custom-mode tables. Brings in the development dialect. |
| [MavLink.Net.ArduPilot](https://www.nuget.org/packages/MavLink.Net.ArduPilot) | `ArduPilotController`: Copter, Plane, Rover, Sub and Tracker modes, and the `ardupilotmega` dialect with its includes. |
| [MavLink.Net](https://www.nuget.org/packages/MavLink.Net) | All of the above. |

## Why MavLink.Net?

- **No allocations on the wire path.** Every message is a struct, laid out exactly as its
  MAVLink payload, so the frame writer and reader copy it to and from a `Span<byte>` directly. Text
  fields are `string` properties for convenience; reading or setting one allocates, so on hot paths use
  the matching `<field>_span` accessor, which gives the raw bytes without allocating.
- **Messages as Rx streams.** Received messages are published as `IObservable` streams, giving a
  publish/subscribe message bus in the spirit of PX4's internal uORB bus, with the full power of Rx.
  Subscribing by message type, filtering by system and component, async command/acknowledge handling and
  composing several streams are each a LINQ expression, so complex message handling takes little code
  and stays easy to read.
- **Idiomatic generated code.** One file per message, one namespace per dialect XML file, typed enum
  fields, `string` text fields, and documentation from the XML. Dialects are registered explicitly, and
  id collisions between dialects are reported instead of silently overwriting each other.
- **Proven wire compatibility.** Every generated message is checked against golden vectors produced by
  pymavlink's independent Python implementation (see [tests/README.md](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net?path=/tests/README.md)),
  and the generated code records hashes of the XML it was generated from.

## Documentation

- [MavLink.Net.Core](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net?path=/src/MavLink.Net/ReadMe.md):
  the listener, commander and controller, disposal, error handling, dialects and registration.
- [Tests](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net?path=/tests/README.md): the test
  projects, the shared TestKit, and how the golden vectors are generated and checked.
- [MavLink.Net.CodeGen](https://dev.azure.com/xdevapps/MavLink.Net/_git/CodeGenerator.Task): generating
  C# for your own MAVLink dialect.

## Building

```powershell
dotnet build MavLink.Net.slnx
dotnet test --solution MavLink.Net.slnx
dotnet pack MavLink.Net.slnx    # all five packages, at one version
```

The generated dialect code is committed, so building needs no Python. Python 3 is needed only when the
code is regenerated, after a MavLink.Net.CodeGen package update.

## Versioning

Every package in this repo ships at one version. `BuildInfo.txt` holds `[Release Version]`; CI computes
the build's versions from it with XDev.EasyVersion and stamps them into each project before building:
`PackageVersion` gets the prerelease tag (e.g. `0.4.0-alpha003`), while `Version` and `FileVersion` stay
numeric. The roll-up's `MavLink.Net.nuspec` `<version>` is stamped with the same `PackageVersion`. Local
builds use the placeholders in each project: `0.4.0`, packed as `0.4.0-local`.

The core package continues the existing `MavLink.Net.Core` history on nuget.org from 0.4.0; earlier
versions are the legacy library.
