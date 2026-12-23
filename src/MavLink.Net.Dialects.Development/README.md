# MavLink.Net.Dialects.Development

<img src="https://dev.azure.com/xdevapps/MavLink.Net/_apis/git/repositories/CodeGenerator.Task/items?path=/src/Designer-mav-dark.png&versionDescriptor.versionType=commit&versionDescriptor.version=de171a197c0646ae70a9bb1db6a68b5105c93db6&api-version=7.0" alt="MavLink.Net" width="200" height="200" align="left">

Latest release: [![NuGet stable](https://img.shields.io/nuget/v/MavLink.Net.Dialects.Development)](https://www.nuget.org/packages/MavLink.Net.Dialects.Development)

Latest build: [![NuGet pre-release](https://img.shields.io/nuget/vpre/MavLink.Net.Dialects.Development)](https://www.nuget.org/packages/MavLink.Net.Dialects.Development)

Alpha builds: [Mavlink.Net feed](https://dev.azure.com/xdevapps/MavLink.Net/_artifacts/feed/Mavlink.Net/NuGet/MavLink.Net.Dialects.Development)
(NuGet source `https://pkgs.dev.azure.com/xdevapps/MavLink.Net/_packaging/Mavlink.Net/nuget/v3/index.json`)

Build status: [![Build status](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/164?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=164&branchName=master-dev) [ReleasePipeline](https://xdevapps.visualstudio.com/MavLink.Net/_release?_a=deployments&view=mine&definitionId=1)

Tests: [![PR validation](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/155?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155&branchName=master-dev) [![Tests](https://img.shields.io/azure-devops/tests/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155) [![Coverage](https://img.shields.io/azure-devops/coverage/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155)

Source [repo](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net) · GitHub [mirror](https://github.com/jasells/Mavlink.Net)

The MAVLink `development.xml` dialect for [MavLink.Net](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net): messages and commands proposed for
`common.xml`. They are work in progress upstream and may change. PX4 uses this dialect, and
MavLink.Net.Px4 registers it for you. Part of the MavLink.Net packages; `dotnet add package MavLink.Net`
adds them all.

Only `development.xml` itself is in this package; the `common` types it includes come from
MavLink.Net.Core. Dialects are not registered automatically:

```csharp
MavlinkRegistry.RegisterDialect(DevelopmentDialect.Instance);
```

`development` defines its own `MAV_CMD` with only its additions, so importing both
`MavLink.Net.Dialects.Common` and `MavLink.Net.Dialects.Development` makes `MAV_CMD` ambiguous. Import one
and alias the other:

```csharp
using MavLink.Net.Dialects.Common;
using Development = MavLink.Net.Dialects.Development;
```

Generated from the upstream MAVLink XML by
[MavLink.Net.CodeGen](https://dev.azure.com/xdevapps/MavLink.Net/_git/CodeGenerator.Task), and checked against pymavlink's golden vectors.
See the [MavLink.Net.Core documentation](https://dev.azure.com/xdevapps/MavLink.Net/_git/MavLink.Net?path=/src/MavLink.Net/ReadMe.md) for dialects, registration and id conflicts.
