using System.Runtime.Versioning;

// The oldest Windows HiveMind supports (Windows 10 1809, Server 2019). HiveMind.Interop carries the
// same attribute, so without it CA1416 (an error here) rejects the call to ProcessHardening.Apply().
// The net10.0-windows target framework alone means Windows 7, and SupportedOSPlatformVersion can't
// go above the target framework's platform version (NETSDK1135).
[assembly: SupportedOSPlatform("windows10.0.17763")]
