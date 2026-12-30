using System;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Options;
using OpenScctGame.Render.Characters;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The balaclavas painted over the merc's face, on a plain stand-in for the retail picture.</summary>
public sealed class BalaclavaPaintTests
{
    private const int Size = 128;

    private static readonly (float U, float V) LeftEye = (0.500f, 0.528f), RightEye = (0.786f, 0.528f), Mouth = (0.657f, 0.798f), Nose = (0.643f, 0.525f), Cheek = (0.52f, 0.74f);

    [Fact]
    public void AFullOneShowsTheEyesInOneOpeningAndCoversTheMouth()
    {
        (byte[] face, int wide) = BalaclavaPaint.Paint(Face(), Size, BalaclavaPaint.Full);
        Assert.Equal(512, wide);
        Assert.True(Red(face, wide, LeftEye) > 120 && Red(face, wide, RightEye) > 120 && Red(face, wide, Nose) > 90);
        Assert.True(Red(face, wide, Mouth) < 60 && Red(face, wide, Cheek) < 60);
    }

    [Fact]
    public void AClosedOneKeepsTheTwoEyeHoles()
    {
        (byte[] face, int wide) = BalaclavaPaint.Paint(Face(), Size, BalaclavaPaint.Closed);
        Assert.True(Red(face, wide, LeftEye) > 120 && Red(face, wide, RightEye) > 120);
        Assert.True(Red(face, wide, Nose) < 60 && Red(face, wide, Mouth) < 60);
    }

    [Fact]
    public void TheHeatSkinIsCoolWhereTheClothCoversIt()
    {
        (byte[] full, int wide) = BalaclavaPaint.PaintHeat(Face(), Size, BalaclavaPaint.Full);
        (byte[] closed, _) = BalaclavaPaint.PaintHeat(Face(), Size, BalaclavaPaint.Closed);
        // The openings keep the skin's own warmth. Covered parts have the cloth's, with no hem or knit in it.
        Assert.All(new[] { LeftEye, RightEye }, at => Assert.True(Red(full, wide, at) > 190 && Red(closed, wide, at) > 190));
        Assert.True(Red(full, wide, Nose) > 150);
        Assert.InRange(Red(closed, wide, Nose), 20, 30);
        Assert.All(new[] { full, closed }, heat => Assert.InRange(Red(heat, wide, Mouth), 20, 30));
    }

    [Fact]
    public void NothingOffTheFaceChanges()
    {
        byte[] own = Face();
        (byte[] face, int wide) = BalaclavaPaint.Paint(own, Size, BalaclavaPaint.Full);
        foreach ((float u, float v) in new[] { (0.1f, 0.1f), (0.2f, 0.9f), (0.97f, 0.5f), (0.6f, 0.2f) })
        {
            int at = (((int)(v * wide) * wide) + (int)(u * wide)) * 4, from = (((int)(v * Size) * Size) + (int)(u * Size)) * 4;
            Assert.Equal(own.AsSpan(from, 4).ToArray(), face.AsSpan(at, 4).ToArray());
        }
    }

    [Fact]
    public void EveryBalaclavaOfTheCatalogueHasACut() =>
        Assert.All(CosmeticCatalog.Balaclavas, b => Assert.Contains(b.Pattern, new[] { BalaclavaPaint.Full, BalaclavaPaint.Closed }));

    [Fact]
    public void TheSettingsWearOneBesideTheAccountsLook()
    {
        var settings = new GameSettings { CosmeticsMerc = ["merc.ar.golden"], CosmeticsBalaclava = "merc.head.full" };
        Assert.Equal(("merc.head.full", "merc.ar.golden"), (settings.OwnLook(CosmeticSide.Merc)[CosmeticSlot.Headwear]?.Id, settings.OwnLook(CosmeticSide.Merc)[CosmeticSlot.GunAr]?.Id));
        Assert.True(settings.OwnLook(CosmeticSide.Spy).IsDefault);
        Assert.Contains("cosmetics_balaclava", settings.ToJson(), StringComparison.Ordinal);
    }

    /// <summary>Dark cloth with three holes of skin where the retail picture has them, on a grey ground.</summary>
    private static byte[] Face()
    {
        var rgba = new byte[Size * Size * 4];
        for (int i = 0; i < Size * Size; i++)
        {
            float u = ((i % Size) + 0.5f) / Size, v = ((i / Size) + 0.5f) / Size;
            bool on = u is > 0.36f and < 0.93f && v is > 0.37f and < 0.95f;
            bool skin = In(LeftEye, 0.112f, 0.093f) || In(RightEye, 0.112f, 0.093f) || In(Mouth, 0.105f, 0.075f);
            (rgba[i * 4], rgba[(i * 4) + 1], rgba[(i * 4) + 2], rgba[(i * 4) + 3]) = !on ? ((byte)90, (byte)91, (byte)92, (byte)200) : skin ? ((byte)200, (byte)150, (byte)130, (byte)255) : ((byte)24, (byte)24, (byte)28, (byte)255);

            bool In((float U, float V) at, float wide, float high)
            {
                float x = (u - at.U) / wide, y = (v - at.V) / high;
                return (x * x) + (y * y) < 1f;
            }
        }

        return rgba;
    }

    private static int Red(byte[] rgba, int wide, (float U, float V) at) => rgba[(((int)(at.V * wide) * wide) + (int)(at.U * wide)) * 4];
}
