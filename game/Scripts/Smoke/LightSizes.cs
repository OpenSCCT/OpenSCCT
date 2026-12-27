using Godot;

namespace OpenScctGame.Smoke;

/// <summary>The windows every light page is checked in: 4:3, 5:4, 16:10, 16:9 and ultrawide up to 32:9.</summary>
public static class LightSizes
{
    public static readonly Vector2I[] All =
    [
        new(800, 600), new(1024, 768), new(1280, 720), new(1280, 800), new(1280, 1024), new(1366, 768), new(1600, 900),
        new(1920, 1080), new(1920, 1200), new(2560, 1080), new(2560, 1440), new(3440, 1440), new(3840, 1080),
        new(3840, 1600), new(3840, 2160), new(5120, 1440),
    ];
}
