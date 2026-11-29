# MavLink.Net.CodeGen

Generates [MavLink.Net](https://xdevapps.visualstudio.com/DefaultCollection/MavLink.Net/_git/MavLink.Net)
C# from your MAVLink dialect XML at build time.  You don't need this build tool to use packages (custom dialect libs) built from this.

## Requirements

- **Python 3**, but only if you need to *regenerate*. The generated code is committed, together with a
  `MavlinkBuildInfo.g.cs` manifest of input hashes. A build regenerates only when the XML, the generator
  or the options changed; otherwise it just compares hashes. CI agents, and anyone not editing the XML,
  need no Python.
- Python is found through `py -3`, `python3` or `python` on PATH, or a per-user python.org install on
  Windows. Set `MavlinkPython` to choose one. No Python packages are needed; if `lxml` is installed, the
  XML is also validated against the schema.

## Usage

```xml
<ItemGroup>
  <PackageReference Include="MavLink.Net" Version="1.*" />
  <PackageReference Include="MavLink.Net.CodeGen" Version="1.*" />
  <MavlinkDialect Include="message_definitions\acme.xml" Namespace="Acme.Mavlink" />
</ItemGroup>
```

`acme.xml` can `<include>common.xml</include>`. Upstream definitions are bundled and searched after the
file's own folder. Build once, then commit everything under `Generated\`: the manifest
`Generated\MavlinkBuildInfo.g.cs` and a folder per generated dialect:

```
Generated\
  MavlinkBuildInfo.g.cs
  acme\
    Enums.g.cs                   the enums (and enum entries) acme.xml defines
    AcmeDialect.g.cs             the MessageId enum and the dialect class
    mavlink_acme_status_t.g.cs   one file per message
```

One file per message keeps diffs readable and each file small; coverage reports, for instance, embed
the whole source file in every class's page. Files the task no longer generates are deleted on the next
regeneration, along with folders left empty; anything else under `Generated\` is left alone.

Then register the dialect at startup. Generated dialects never register themselves, so registration order
is call order, last one wins, similar to many IoC frameworks:

```csharp
MavlinkRegistry.RegisterDialect(AcmeDialect.Instance);
```

### `MavlinkDialect` metadata

| Metadata | Default | Meaning |
|---|---|---|
| `Emit` | `root` | `root`: generate this file only; its includes come from the packages that already generate them (MavLink.Net for minimal/standard/common). `all`: also generate every included file. |
| `Namespace` | the file's `<namespace>`, else `MavLink.Net.Dialects.<Name>` | Namespace of this file's types. Included files keep theirs, so your typed fields refer to MavLink.Net's types. |
| `WireProtocol` | `2.0` | `2.0` or `1.0`. |

### Properties

| Property | Default | Meaning |
|---|---|---|
| `MavlinkGeneratedDir` | `$(MSBuildProjectDirectory)\Generated\` | Where generated code and the manifest go. |
| `MavlinkIncludePath` | bundled `message_definitions\v1.0\` | Folders searched for `<include>`d XML. |
| `MavlinkPython` | (search) | Python 3 interpreter. |
| `MavlinkForceRegenerate` | `false` | Regenerate even when the inputs are unchanged. Needs Python 3. For checking that a machine reproduces the committed code: build with `-p:MavlinkForceRegenerate=true`, then fail if `git status --porcelain` lists anything under `Generated` (it reports new files too, which `git diff` does not). |
| `MavlinkCheckAgainstUpstream` | `true` | Warn (MAVGEN001/002) when a message id or MAV_CMD value is defined differently in upstream `all.xml`. Add `MavlinkCheckAgainst` items to check other XML too. |
| `MavlinkGeneratorPath` | bundled `tools\` | Folder containing the `pymavlink` package, for using another generator checkout. |
| `MavlinkRegistrationHint` | `true` | After regenerating, print the `RegisterDialect` call to add. |

The generator writes LF line endings on every OS. If you commit the generated code and check that a
build reproduces it, add `**/Generated/** text eol=lf` to `.gitattributes`. Otherwise a Windows
checkout with `core.autocrlf` gets CRLF files, and every one shows as changed after regenerating.

The package also sets `AllowUnsafeBlocks`, because generated payload structs declare fixed buffers. Code
that uses them needs no unsafe context.

### Diagnostics

| Code | Meaning |
|---|---|
| MAVGEN001 / 002 | A message id / MAV_CMD value is defined differently in another dialect. Prefer an id unique across dialects. |
| MAVGEN010 | Inputs changed and no Python 3 was found. |
| MAVGEN020–025 | A dialect file is missing or invalid, an include can't be found, two files share a name, or metadata is invalid. |
| MAVGEN030–032 | The generator is missing, timed out or failed. |

## Licensing

The task assembly is MIT. The package bundles two third-party components:
- the C# path of the pymavlink generator (`tools/pymavlink`), GPL-3.0-or-later
- the upstream MAVLink XML (`message_definitions`), (L)GPL v3

The task runs the generator as a separate process. **Generated code is not covered by the GPL:** the
MAVLink license grants an explicit MIT exception for generator output. See `THIRD-PARTY-NOTICES.txt`.
