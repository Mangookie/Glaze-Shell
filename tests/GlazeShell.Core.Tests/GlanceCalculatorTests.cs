using GlazeShell.Core.Glance;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GlazeShell.Core.Tests;

[TestClass]
public sealed class GlanceCalculatorTests
{
    [TestMethod]
    [DataRow("= 1250 * 0,18", "225")]
    [DataRow("= 10 - 2 * (3 + 1)", "2")]
    [DataRow("= -8 / 2 / 2", "-2")]
    [DataRow("2.54 cm in inch", "1")]
    [DataRow("3 км в м", "3000")]
    [DataRow("1 h to min", "60")]
    public void Computes(string input, string expected) => Assert.AreEqual(expected, GlanceCalculator.Evaluate(input));

    [TestMethod]
    [DataRow("=1 / 0")]
    [DataRow("=1 + (3")]
    [DataRow("= 1 1")]
    [DataRow("= 4; start")]
    [DataRow("3 kg in m")]
    [DataRow("=999999999999999999999999999999999999")]
    public void Rejects(string input) => Assert.IsNull(GlanceCalculator.Evaluate(input));
}
