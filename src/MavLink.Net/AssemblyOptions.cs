
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MavLink.Net.Tests")]

// The shared test kit's FakeVehicle uses the commander's heartbeat-period constructor.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MavLink.Net.TestKit")]

// The benchmarks count at the raw datagram stage (PacketRx) so the current loop is compared with the
// legacy one on equal terms, rather than against its decoded output.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MavLink.Net.Benchmarks")]