using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;

namespace OpenScct.Net.Cosmetics;

/// <summary>
/// The "Own colour" items (OpenSCCT's own): a suit, light or laser in any colour the player picks, the reward for level 55
/// at the last prestige (<see cref="Progression.RankRewards"/>). A choice is saved as the item's id with the colour behind
/// it, "spy.body.own#33FF20". In a packed look the colours stand in the bytes of the retired pistols and guns, which no
/// game draws. Older games and servers know no item with these look codes and draw the retail look.
/// </summary>
public static class OwnColour
{
    /// <summary>What a suit's colour is multiplied over: the neutral finish the content builder paints ("Urban grey").</summary>
    public const uint SuitBase = 0x9AA0A8;

    /// <summary>
    /// The darkest a suit can be, as its strongest channel. The retail suit and Night Ops are darker, so no colour hides
    /// a spy better than those do.
    /// </summary>
    public const int DarkestSuit = 0x58;

    private const char Mark = '#';

    // The first of a slot's three bytes in the look, and all nine of them.
    private const int SuitByte = 6, LightByte = 9, LaserByte = 12;
    private static readonly UInt128 s_bytes = ((UInt128.One << 72) - 1) << (8 * SuitByte);
    private static readonly CosmeticSlot[] s_slots = [CosmeticSlot.Body, CosmeticSlot.Light, CosmeticSlot.Laser];

    /// <summary>Items in the colours seen so far. Views ask for them every frame.</summary>
    private static readonly ConcurrentDictionary<(int Bit, uint Rgb), CosmeticItem> s_made = new();

    /// <summary>The own-colour item of a slot, or null for a slot that has none.</summary>
    public static CosmeticItem? ItemOf(CosmeticSide side, CosmeticSlot slot) =>
        CosmeticCatalog.All.FirstOrDefault(i => i.Own && i.Side == side && i.Slot == slot);

    /// <summary>The item in a colour (0xRRGGBB), brought into what the slot allows.</summary>
    public static CosmeticItem In(CosmeticItem item, uint rgb)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.Own) return item;
        rgb = Allowed(item.Slot, rgb);
        if (s_made.TryGetValue((item.Bit, rgb), out CosmeticItem? made)) return made;
        // Dragging through a colour field makes many. They are cheap to make again.
        if (s_made.Count > 4096) s_made.Clear();
        (float hue, _, _) = Hsv(rgb);
        return s_made.GetOrAdd((item.Bit, rgb), item with
        {
            Id = item.BaseId + Mark + rgb.ToString("X6", CultureInfo.InvariantCulture), Rgb = rgb, Hue = hue,
        });
    }

    /// <summary>
    /// The nearest allowed colour. A light or laser is always at full strength: the game draws it as bright as the retail
    /// one, so only its hue and paleness are the player's. A suit has a floor (<see cref="DarkestSuit"/>).
    /// </summary>
    public static uint Allowed(CosmeticSlot slot, uint rgb)
    {
        rgb &= 0xFFFFFF;
        int r = (int)(rgb >> 16), g = (int)((rgb >> 8) & 0xFF), b = (int)(rgb & 0xFF), most = Math.Max(r, Math.Max(g, b));
        int wanted = slot == CosmeticSlot.Body ? Math.Max(most, DarkestSuit) : 255;
        if (most == wanted) return rgb;
        if (most == 0) return (uint)((wanted << 16) | (wanted << 8) | wanted);
        uint Lift(int channel) => (uint)(((channel * wanted) + (most / 2)) / most);
        return (Lift(r) << 16) | (Lift(g) << 8) | Lift(b);
    }

    /// <summary>Hue in degrees, saturation and value 0..1.</summary>
    public static (float Hue, float Saturation, float Value) Hsv(uint rgb)
    {
        float r = ((rgb >> 16) & 0xFF) / 255f, g = ((rgb >> 8) & 0xFF) / 255f, b = (rgb & 0xFF) / 255f;
        float most = Math.Max(r, Math.Max(g, b)), span = most - Math.Min(r, Math.Min(g, b));
        if (span <= 0f) return (0f, 0f, most);
        float hue = most == r ? (g - b) / span : most == g ? ((b - r) / span) + 2f : ((r - g) / span) + 4f;
        return ((hue < 0f ? hue + 6f : hue) * 60f, span / most, most);
    }

    /// <summary>The item of an id with a colour behind it, or null.</summary>
    internal static CosmeticItem? Parse(string id)
    {
        int at = id.IndexOf(Mark, StringComparison.Ordinal);
        return at > 0 && id.Length == at + 7 && CosmeticCatalog.Find(id[..at]) is { Own: true } item &&
            uint.TryParse(id.AsSpan(at + 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb) ? In(item, rgb) : null;
    }

    internal static string WithoutColour(string id) => id.IndexOf(Mark, StringComparison.Ordinal) is > 0 and var at ? id[..at] : id;

    private static int ByteOf(CosmeticSlot slot) => slot switch
    {
        CosmeticSlot.Body => SuitByte,
        CosmeticSlot.Light => LightByte,
        _ => LaserByte,
    };

    /// <summary>Whether the retired slots' bytes hold colours in this look.</summary>
    internal static bool Used(UInt128 look)
    {
        foreach (CosmeticSlot slot in s_slots)
        {
            if (CosmeticCatalog.ByLookCode(slot, (byte)(look >> (8 * (int)slot))) is { Own: true }) return true;
        }

        return false;
    }

    internal static CosmeticItem Read(UInt128 look, CosmeticItem item) => In(item, (uint)(look >> (8 * ByteOf(item.Slot))) & 0xFFFFFF);

    /// <summary>The look with the bytes ready for what a slot now wears: its colour, or none.</summary>
    internal static UInt128 Write(UInt128 look, CosmeticSlot slot, CosmeticItem? item)
    {
        bool own = item is { Own: true };
        if (!Used(look))
        {
            // What is left of a retired gun's finish makes room.
            if (own) look &= ~s_bytes;
            else return look;
        }

        if (!s_slots.Contains(slot)) return look;
        int shift = 8 * ByteOf(slot);
        look &= ~((UInt128)0xFFFFFF << shift);
        return own ? look | ((UInt128)Allowed(slot, item!.Rgb) << shift) : look;
    }
}
