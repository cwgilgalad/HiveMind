using HiveMind.Interop.Platform;

namespace HiveMind.Interop.Tests.Platform;

public sealed class WindowDpiTests
{
    [Fact]
    public void ScaleOf_WithoutAWindow_IsOne() => Assert.Equal(1, WindowDpi.ScaleOf(0));
}
