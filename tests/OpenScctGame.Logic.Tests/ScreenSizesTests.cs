using System.Linq;
using OpenScctGame.Options;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class ScreenSizesTests
{
    [Fact]
    public void AnUltrawideScreenOffersEveryShapeThatFits()
    {
        var sizes = ScreenSizes.Offer(3440, 1440, [(3440, 1440), (1280, 1024), (1176, 664), (720, 576)], null);
        Assert.Contains((1280, 1024), sizes); // 5:4
        Assert.Contains((1024, 768), sizes);
        Assert.Contains((1920, 1200), sizes);
        Assert.Contains((2560, 1440), sizes);
        Assert.Contains((2560, 1080), sizes);
        Assert.Contains((3440, 1440), sizes);
        Assert.Contains((1176, 664), sizes); // the monitor's own mode
        Assert.DoesNotContain((720, 576), sizes); // the menus need 800 x 600
        Assert.DoesNotContain((3840, 2160), sizes);
        Assert.Equal(sizes.Count, sizes.Distinct().Count());
    }

    [Fact]
    public void ATypedSizeStaysInTheList() =>
        Assert.Contains((1234, 700), ScreenSizes.Offer(1920, 1080, [], (1234, 700)));

    [Theory]
    [InlineData(1280, 1024, 3440, 1440, 1280, 1024)]
    [InlineData(3840, 2160, 1920, 1080, 1920, 1080)]
    [InlineData(3440, 1440, 1920, 1080, 1920, 804)]
    [InlineData(16384, 480, 1920, 1080, 1920, 600)] // never under 800 x 600
    public void ASizeFromALargerMonitorIsMadeToFit(int w, int h, int screenW, int screenH, int fitW, int fitH) =>
        Assert.Equal((fitW, fitH), ScreenSizes.FitWithin((w, h), screenW, screenH));

    [Theory]
    [InlineData(1280, 1024, "1280 x 1024 (5:4)")]
    [InlineData(1600, 1200, "1600 x 1200 (4:3)")]
    [InlineData(1920, 1200, "1920 x 1200 (16:10)")]
    [InlineData(1366, 768, "1366 x 768 (16:9)")]
    [InlineData(3440, 1440, "3440 x 1440 (21:9)")]
    [InlineData(2560, 1080, "2560 x 1080 (21:9)")]
    [InlineData(5120, 1440, "5120 x 1440 (32:9)")]
    [InlineData(1000, 900, "1000 x 900")]
    public void TheListNamesTheShape(int w, int h, string label) => Assert.Equal(label, ScreenSizes.Label(w, h));

    [Fact]
    public void ThePictureIsTheChosenSizeOrReloadedsSixteenByNine()
    {
        Assert.Null(ScreenSizes.PictureFor(1920, 1080, null, capWide: true));
        Assert.Equal((2560, 1440), ScreenSizes.PictureFor(3440, 1440, null, capWide: true));
        Assert.Null(ScreenSizes.PictureFor(3440, 1440, null, capWide: false)); // menus, and the ultrawide view
        Assert.Equal((1280, 1024), ScreenSizes.PictureFor(3440, 1440, (1280, 1024), capWide: true));
        Assert.Equal((1920, 1080), ScreenSizes.PictureFor(3440, 1440, (2560, 1080), capWide: true));
        Assert.Equal((2560, 1080), ScreenSizes.PictureFor(3440, 1440, (2560, 1080), capWide: false));
        Assert.Null(ScreenSizes.PictureFor(0, 0, null, capWide: true)); // a minimised window
    }

    [Theory]
    [InlineData("Auto", 1920, 1080)]
    [InlineData("4:3", 1440, 1080)]
    [InlineData("16:10", 1728, 1080)]
    [InlineData("21:9", 1920, 810)]
    public void The_aspect_ratio_is_chosen_apart_from_the_resolution(string name, int width, int height)
    {
        float aspect = ScreenSizes.AspectOf(name);
        Assert.Equal((width, height), ScreenSizes.PictureFor(3840, 2160, (1920, 1080), capWide: false, aspect));
        Assert.Equal((width, height), ScreenSizes.PictureFor(1920, 1080, null, capWide: false, aspect) ?? (1920, 1080));
    }

    [Fact]
    public void A_shape_the_size_already_has_changes_nothing_and_small_pictures_still_hold_the_menus()
    {
        Assert.Null(ScreenSizes.PictureFor(3440, 1440, null, capWide: false, ScreenSizes.AspectOf("21:9")));
        Assert.Equal((2133, 600), ScreenSizes.PictureFor(800, 600, null, capWide: false, ScreenSizes.AspectOf("32:9")));
    }

    [Theory]
    [InlineData("Windowed")]
    [InlineData("BorderlessFullscreen")]
    [InlineData("Fullscreen")]
    public void SavedDisplayModesKeepTheirValue(string mode) =>
        Assert.Equal(mode, GameSettings.FromJson("{\"display_mode\":\"" + mode + "\"}").DisplayMode);

    [Fact]
    public void TheScreenSettingsSurviveTheFileAndBadValuesFallBack()
    {
        var s = new GameSettings { FullscreenResolution = "1280 X 1024", PictureFit = "keep", Ultrawide = true };
        s.Clamp();
        GameSettings read = GameSettings.FromJson(s.ToJson());
        Assert.Equal("1280x1024", read.FullscreenResolution);
        Assert.Equal("Keep", read.PictureFit);
        Assert.True(read.Ultrawide);

        GameSettings old = GameSettings.FromJson("""{"display_mode":"BorderlessFullscreen","resolution":"1280x720","picture_fit":"round","fullscreen_resolution":"huge"}""");
        Assert.Equal("", old.FullscreenResolution); // the old window size never becomes a fullscreen size
        Assert.Equal("Stretch", old.PictureFit);
        Assert.False(old.Ultrawide);
    }
}
