using HiveMind.Interop;

namespace HiveMind.Broker;

/// <summary>The entry point of the elevated broker.</summary>
internal static class Program
{
    private const string SelfTestArgument = "--self-test";

    private static int Main(string[] args)
    {
        if (!ProcessHardening.Apply())
        {
            return (int)BrokerExitCodes.HardeningFailed;
        }

        return (int)(args is [SelfTestArgument] ? BrokerExitCodes.Ok : BrokerExitCodes.UsageError);
    }
}
