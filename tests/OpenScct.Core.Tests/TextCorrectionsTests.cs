using OpenScct.Core.Uc;
using Xunit;

namespace OpenScct.Core.Tests;

public sealed class TextCorrectionsTests
{
    [Theory]
    [InlineData("Test device desactivated", "Test device deactivated")]
    [InlineData("Desactivated", "Deactivated")]
    [InlineData("DESACTIVATED!", "DEACTIVATED!")]
    [InlineData("It was Desactivated, then desactivated.", "It was Deactivated, then deactivated.")]
    public void TheWordIsCorrectedAnywhereInTheText(string text, string corrected) => Assert.Equal(corrected, TextCorrections.Apply(text));

    [Theory]
    [InlineData("Appareil désactivé")]
    [InlineData("Dispositivo desactivado")]
    [InlineData("Dispositivo disattivato")]
    [InlineData("DesactivationSound")]
    [InlineData("bIsDesactivatedNow")]
    [InlineData("")]
    public void OtherLanguagesAndNamesStay(string text) => Assert.Same(text, TextCorrections.Apply(text));
}
