using System.Runtime.Versioning;

// Without this, CA1416 (an error here) rejects the calls into Windows-only code. The tests that use
// these fixtures still skip themselves at run time on other platforms.
[assembly: SupportedOSPlatform("windows10.0.17763")]
