namespace HiveMind.Broker;

/// <summary>The exit codes of <c>HiveMind.Broker.exe</c>.</summary>
public enum BrokerExitCodes
{
    /// <summary>The broker did what it was asked.</summary>
    Ok = 0,

    /// <summary>The arguments were not ones the broker accepts.</summary>
    UsageError = 2,

    /// <summary>Windows refused the DLL search hardening, so the broker stopped before doing anything else.</summary>
    HardeningFailed = 3,
}
