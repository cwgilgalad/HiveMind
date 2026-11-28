using System.Runtime.Versioning;

// Without this, CA1416 (an error here) rejects the calls into Windows-only code. The tests still
// skip themselves at run time on other platforms.
[assembly: SupportedOSPlatform("windows10.0.17763")]
