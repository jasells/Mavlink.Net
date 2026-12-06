# Tests

[![PR validation](https://dev.azure.com/xdevapps/MavLink.Net/_apis/build/status/155?branchName=master-dev)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155&branchName=master-dev) [![Tests](https://img.shields.io/azure-devops/tests/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155) [![Coverage](https://img.shields.io/azure-devops/coverage/xdevapps/MavLink.Net/155)](https://dev.azure.com/xdevapps/MavLink.Net/_build/latest?definitionId=155)

The PR validation pipeline force-regenerates every dialect (`-p:MavlinkForceRegenerate=true`), fails if
that changes any committed generated code (`tools/Assert-GeneratedUnchanged.ps1`), then runs every test
project below with coverage.

| Project | What it tests |
|---|---|
| `MavLink.Net.Tests` | Core: frame reader/writer, registry, listener, commander, controller, missions, the built-in dialects (minimal, standard, common) |
| `MavLink.Net.Px4.Tests` | `MavLink.Net.Px4` and the development dialect |
| `MavLink.Net.ArduPilot.Tests` | `MavLink.Net.ArduPilot` and its six dialects (ardupilotmega + includes) |
| `MavLink.Net.TestKit` | Not a test project: shared helpers (see below) |

Run them with `dotnet test --project tests/<Project>/<Project>.csproj`. The runner is
Microsoft.Testing.Platform (`global.json`), which needs `--project`: given a bare path it finds zero
tests. Each test project lists its own packages. Keep their versions the same across projects, and
include `Microsoft.Testing.Extensions.CodeCoverage` in every test project: without it, a project reports
no coverage (Fine Code Coverage, or `dotnet test`'s coverage option).

Socket tests use real loopback UDP. Each test class owns a band of ports (`BasePort`), and every test
within it uses its own offset. Keep new ones unique, including offsets passed through `[InlineData]`.
Two listeners on one port both bind successfully, and the clash shows up as an intermittently missing
message rather than an error (see `Loopback`).

## MavLink.Net.TestKit

A class library the test projects reference. It isn't a test project itself: under xunit v3 a test project
is an executable, and test projects can't reference each other.

- `FakeVehicle`: a loopback fake autopilot. It handles command acks, parameters, the mission microservice,
  and a configurable heartbeat. `StartControllerAsync` stands up a started `MavController` (or a derived
  one) against it.
- `Frames`, `Loopback`: frame building and sending helpers.
- `DialectConformance`: structural checks and a round trip for every message of any `IMavlinkDialect`.
- `GoldenVectors`: checks generated code against the golden vectors.

`DialectConformance` and `GoldenVectors` work on any dialect, so a dialect package built elsewhere (e.g. a
custom firmware's) can run the same checks against its own generated code.

## Two kinds of dialect check

Every generated dialect gets both, from the `GoldenVectorTests` class in its test project:

1. **`DialectConformance.Check(dialect)`: internal consistency.** It proves the generated struct, its
   metadata, and MavLink.Net's frame writer and reader all agree:
   - **Metadata:** dialect name and namespace; lengths; the struct's static `IMavlinkMessage` members equal
     the registered metadata.
   - **Layout:** the struct is unmanaged and exactly the payload size; fields are contiguous; base fields
     are in MAVLink 2 wire order (largest element first); a field starts at the extensions boundary.
   - **Round trip:** a deterministic payload goes through writer → reader → identical bytes, both full and
     with the trailing half zero, which exercises MAVLink 2 truncation.

   It can't catch a mistake all three share. For example, if the generator computed CRC_EXTRA wrongly,
   writer and reader would agree with each other and still fail against a real vehicle. That's what the
   vectors are for.

2. **`GoldenVectors.Check(...)`: agreement with an independent implementation.** See below.

## Golden vectors

`tests/vectors/<dialect>.v2.json`, one per dialect XML file, all committed. Each holds, for every message
the file defines, field values and the exact MAVLink 2 frame **pymavlink's Python implementation**
produces for them.

pymavlink's Python code computes CRC_EXTRA, wire field order and payload truncation itself, independently
of our C# generator and frame code. Matching it proves real wire compatibility. The files are
language-neutral, so the C/C++ a firmware build generates can check itself against the same vectors, and
two implementations that both match them agree with each other.

### How they're generated

By MavLink.Net.CodeGen, **together with the C#**. Each of the three code-generating projects (core,
Development, ArduPilot) sets:

```xml
<MavlinkGenerateVectors>true</MavlinkGenerateVectors>
<MavlinkVectorsDir>..\..\tests\vectors\</MavlinkVectorsDir>
```

so whenever the task regenerates a project's code it also runs pymavlink's `mavgen_vectors.py` (bundled in
the CodeGen package) over the **same bundled XML**, and writes `tests/vectors/<dialect>.v2.json`. The files
are listed in that project's `MavlinkBuildInfo.g.cs` like the code, so a missing one is regenerated and the
forced-regeneration CI check (`tools/Assert-GeneratedUnchanged.ps1`) covers them.

For each XML file, `mavgen_vectors.py` (in the pymavlink fork):

1. **Generates Python code** for that XML with pymavlink's own Python generator, into a temporary folder,
   and imports it. It never uses the installed `pymavlink.dialects`, which might not match the pinned XML.
2. **Builds four cases per message** the file defines:

   | Case | Field values | Exercises |
   |---|---|---|
   | `zeros` | all zero | maximal MAVLink 2 truncation (payload trimmed to 1 byte) |
   | `max` | integers all bits set (unsigned max, signed -1); floats the largest finite float32; `char` bytes 0xFF | widths, signedness, byte order |
   | `random` | seeded random, every field non-zero | general encoding, full-length payload |
   | `trailing` | seeded random, with the trailing half of the base fields (wire order) and every extension field zero | partial truncation; an older sender that omits extensions |

3. **Packs each case with pymavlink** (system 1, component 1, sequence = case index) and writes the field
   values plus the frame as hex.

The values are deterministic: seeded by message id and case. Regenerating from unchanged inputs gives
byte-identical files, so a diff only ever shows real changes.

JSON rules, so every language can compare exactly:
- 64-bit integers are decimal strings (JSON numbers lose precision).
- `char[N]` fields are hex strings of exactly N bytes.
- Other arrays are lists.
- Floats are exactly representable in float32 and never NaN/Inf.

Each file's header records the dialect, the XML file name, its **XML hash** (SHA-256 of the file's text
with CRLF normalised to LF), and the pymavlink commit that generated it (the one the CodeGen package was
packed from).

**When they regenerate:** automatically, whenever the code does: typically after updating the
MavLink.Net.CodeGen package version, which changes the bundled XML or generator. That build needs Python 3
(no Python packages). Commit the changed vectors with the changed code.

### How they're tested

`GoldenVectors.Check(file)` (in the TestKit) runs every vector both ways:

1. **Decode:** the vector's frame goes through `MavlinkFrameReader.TryRead`. It must read `Ok` (a wrong
   CRC_EXTRA or length fails here), with the right message id, system, component and sequence. The decoded
   payload, zero-extended to full length, must equal the payload the vector's field values describe.
2. **Encode:** the payload from the vector's field values goes through `MavlinkFrameWriter.TryWrite`, and
   the frame must equal pymavlink's **byte for byte**, truncation included.

Fields are compared at **byte offsets**, found by reflection with `PayloadLayout`:
- public fields for scalars
- the private `_name` fixed buffers for arrays, whose element type and length come from `FixedBufferAttribute`

This is needed because the generated array properties return `Span<T>`, which reflection can't read.

**Staleness guard:** `GoldenVectors.CheckXmlHash(file, dialect)` compares the file's XML hash with the
hash recorded in the dialect assembly's `MavlinkBuildInfo.XmlHashes`, which MavLink.Net.CodeGen writes
when it generates the code. The two now regenerate together, so this guards against hand edits or a
partial commit; if it fails, rebuild and commit.

**Checking the checks:** `GoldenVectorTests` in `MavLink.Net.Tests` also tampers with vectors on purpose,
and asserts the checks catch each case:
- a corrupted frame byte
- a changed field value (caught on both decode and encode)
- a wrong XML hash

### Adding a dialect

1. Generate its C# with MavLink.Net.CodeGen (a `MavlinkDialect` item). That also records its XML hash.
2. Make sure its project has vectors on (`MavlinkGenerateVectors`, `MavlinkVectorsDir` pointing at
   `tests/vectors/`): the build then writes `tests/vectors/<dialect>.v2.json`. Commit it.
3. In its test project, add the dialect to the `GoldenVectorTests` data, which checks
   `DialectConformance.Check`, `GoldenVectors.Check` and `GoldenVectors.CheckXmlHash`.
