using System;
using System.Collections.Generic;
using Godot;

namespace OpenScctGame.Render;

// What the lights share is made once per map. Setting a global texture makes the engine build the uniform set of every
// material of the map again: 18 to 24 ms on Station, in the frame a light with a new cookie came into view, and again
// after the last light had gone and the next one came.
public sealed partial class SpotShadowLight
{
    private static int s_holds;
    private static bool s_collecting;

    /// <summary>
    /// Prepares the shadow atlas and the layers of <paramref name="cookies"/> while a map loads and keeps them, whatever
    /// lights come and go, until the matching <see cref="ReleaseHold"/>. Call <see cref="BindShared"/> each frame.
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

    /// <summary>Ends a <see cref="Hold"/>: the shared textures go with the last light, or now when there is none.</summary>
    public static void ReleaseHold()
    {
        if (--s_holds == 0 && Array.TrueForAll(s_slots, s => s is null))
        {
            ReleaseShared();
        }
    }
}
