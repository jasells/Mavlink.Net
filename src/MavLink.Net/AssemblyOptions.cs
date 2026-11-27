
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MavLink.Net.Tests")]

// The autopilot test projects link the shared FakeVehicle, which uses the commander's heartbeat-period
// constructor.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MavLink.Net.Px4.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MavLink.Net.ArduPilot.Tests")]

// The benchmarks count at the raw datagram stage (PacketRx) so the current loop is compared with the
// legacy one on equal terms, rather than against its decoded output.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MavLink.Net.Benchmarks")]