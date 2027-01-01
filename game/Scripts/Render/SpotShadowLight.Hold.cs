using System;
using System.Collections.Generic;
using Godot;

namespace OpenScctGame.Render;

// Makes what the lights share once per map. Setting a global texture rebuilds the uniform set of every material (18 to
// 24 ms on Station), which must not happen when a light comes into view.
public sealed partial class SpotShadowLight
{
    private static int s_holds;
    private static bool s_collecting;

    /// <summary>
    /// Makes the shadow atlas and cookie layers while a map loads, until the matching <see cref="ReleaseHold"/>. Call
    /// <see cref="BindShared"/> each frame.
    /// </summary>
    public static void Hold(Data.RenderPack? pack, IEnumerable<Image?> cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        EnsureGlobals(pack);
        if (s_holds == 0 && !s_atlas.IsValid && !s_atlasPending && Array.TrueForAll(s_slots, x => x is null))
        {
            s_mapSize = MapSize;
        }

        s_holds++;
        EnsureAtlas();
        int before = s_cookies.Count;
        s_collecting = true;
        try
        {
            foreach (Image? cookie in cookies)
            {
                CookieLayer(cookie);
            }
        }
        finally
        {
            s_collecting = false;
        }

        if (s_cookies.Count != before)
        {
            ShaderGlobals.Set(s_cookiesName, Cookies());
        }
    }

    /// <summary>Binds the atlas as soon as the render thread has made it, before the first light needs it.</summary>
    public static void BindShared() => BindAtlas();

    /// <summary>Ends a <see cref="Hold"/>. The shared textures go with the last light.</summary>
    public static void ReleaseHold()
    {
        if (--s_holds == 0 && Array.TrueForAll(s_slots, s => s is null))
        {
            ReleaseShared();
        }
    }
}
