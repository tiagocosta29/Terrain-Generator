using NUnit.Framework;
using IslandGen.Generation;

public class ClimateTests
{
    [Test]
    public void TemperatureAndMoistureStayInUnitRange()
    {
        for (int i = 0; i < 5000; i++)
        {
            float x = i * 1.7f, y = i * 2.3f;
            float h = (i % 100) / 100f;
            float t = Climate.Temperature(x, y, h, 5u, 0.001f, 0.8f);
            float m = Climate.Moisture(x, y, 5u, 0.001f);
            Assert.GreaterOrEqual(t, 0f); Assert.LessOrEqual(t, 1f);
            Assert.GreaterOrEqual(m, 0f); Assert.LessOrEqual(m, 1f);
        }
    }

    [Test]
    public void TemperatureFallsWithAltitude()
    {
        float low = Climate.Temperature(500f, 500f, 0.1f, 5u, 0.001f, 0.8f);
        float high = Climate.Temperature(500f, 500f, 0.9f, 5u, 0.001f, 0.8f);
        Assert.Less(high, low);
    }

    [Test]
    public void MoistureIgnoresAltitudeButVariesInSpace()
    {
        float a = Climate.Moisture(100f, 100f, 5u, 0.001f);
        float b = Climate.Moisture(100f, 100f, 5u, 0.001f);
        Assert.AreEqual(a, b);
        Assert.AreNotEqual(a, Climate.Moisture(4000f, 4000f, 5u, 0.001f));
    }

    [Test]
    public void EnvelopeIsOneInsideAndZeroWellOutside()
    {
        var e = new Envelope { Min = 0.4f, Max = 0.6f, Feather = 0.1f };
        Assert.AreEqual(1f, e.Evaluate(0.5f), 1e-5f);
        Assert.AreEqual(0f, e.Evaluate(0.2f), 1e-5f);
        Assert.AreEqual(0f, e.Evaluate(0.8f), 1e-5f);
    }

    [Test]
    public void EnvelopeFeathersAtTheEdges()
    {
        var e = new Envelope { Min = 0.4f, Max = 0.6f, Feather = 0.1f };
        float edge = e.Evaluate(0.35f);
        Assert.Greater(edge, 0f);
        Assert.Less(edge, 1f);
    }

    [Test]
    public void EnvelopeWithZeroFeatherIsAHardGate()
    {
        var e = new Envelope { Min = 0.4f, Max = 0.6f, Feather = 0f };
        Assert.AreEqual(1f, e.Evaluate(0.5f), 1e-6f);
        Assert.AreEqual(0f, e.Evaluate(0.39f), 1e-6f);
    }
}
