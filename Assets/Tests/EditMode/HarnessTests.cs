using NUnit.Framework;

public class HarnessTests
{
    [Test]
    public void Harness_CanSeeRuntimeAssembly()
    {
        // Map lives in Assets/Scripts; if the asmdef wiring is wrong this will not compile.
        Assert.IsNotNull(typeof(Map));
    }
}
