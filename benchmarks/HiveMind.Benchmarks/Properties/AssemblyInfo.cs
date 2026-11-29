using System.Runtime.Versioning;

// Without this, CA1416 (an error here) rejects the calls into Windows-only code.
[assembly: SupportedOSPlatform("windows10.0.17763")]
