using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenScct.Net.Cosmetics;

/// <summary>
/// What a player wears on one side: one item per slot, packed as a byte per <see cref="CosmeticSlot"/> holding the
/// item's stable look code (0 is the retail look); a merc's balaclava stands in the pistol's byte. Sent at join as <c>?SvmLook=</c> (hex) and replicated to every client.
/// </summary>
public readonly record struct CosmeticLook(long Packed, long Extra = 0)
{
    public static CosmeticLook Default => new(0);

    public bool IsDefault => Packed == 0 && Extra == 0;
    public CosmeticItem? this[CosmeticSlot slot]
    {
        get
        {
            CosmeticItem? item = CosmeticCatalog.ByLookCode(slot, (byte)((CosmeticCatalog.LookByte(slot) < 8 ? Packed : Extra) >> (8 * (CosmeticCatalog.LookByte(slot) % 8))));
            return item is null ? null : item.Own ? OwnColour.Read(Bytes, item) : CosmeticCatalog.IsRetired(slot) && OwnColour.Used(Bytes) ? null : item;
        }
    }

    private UInt128 Bytes => ((UInt128)(ulong)Extra << 64) | (ulong)Packed;

    /// <summary>The finish of a gun, by its class or the mesh of its third-person part.</summary>
    public CosmeticItem? WeaponItem(string? classPath) =>
        CosmeticCatalog.WeaponSlot(classPath) is { } slot ? this[slot] : null;

    public CosmeticLook With(CosmeticSlot slot, CosmeticItem? item)
    {
        int at = CosmeticCatalog.LookByte(slot), shift = 8 * at;
        if (at >= 16) throw new ArgumentOutOfRangeException(nameof(slot));
        byte code = CosmeticCatalog.LookCode(slot, item);
        UInt128 look = OwnColour.Write(Bytes, slot, code == 0 ? null : item);
        // A retired gun's finish is never drawn. The own colours have its byte.
        if (!CosmeticCatalog.IsRetired(slot) || !OwnColour.Used(look)) look = (look & ~((UInt128)0xFF << shift)) | ((UInt128)code << shift);
        return new CosmeticLook((long)(ulong)look, (long)(ulong)(look >> 64));
    }

    /// <summary>The look from item ids (unknown ids, and items of another side or slot, are left out).</summary>
    public static CosmeticLook FromIds(CosmeticSide side, IEnumerable<string> ids)
    {
        CosmeticLook look = Default;
        foreach (string id in ids)
        {
            if (CosmeticCatalog.Find(id) is { } item && item.Side == side)
            {
                look = look.With(item.Slot, item);
            }
        }

        return look;
    }

    /// <summary>
    /// The look with every slot that is not the side's, not of the right item, or not unlocked set back to retail.
    /// </summary>
    public CosmeticLook Validate(CosmeticSide side, CosmeticUnlocks unlocks)
    {
        CosmeticLook clean = Default;
        foreach (CosmeticSlot slot in CosmeticCatalog.SlotsOf(side))
        {
            if (this[slot] is { } item && item.Side == side && item.Slot == slot && unlocks.Has(item))
            {
                clean = clean.With(slot, item);
            }
        }

        return clean;
    }

    public string ToHex() => Bytes.ToString("x", CultureInfo.InvariantCulture);

    public static CosmeticLook ParseHex(string? text) =>
        UInt128.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out UInt128 packed)
            ? new CosmeticLook(unchecked((long)(ulong)packed), unchecked((long)(ulong)(packed >> 64))) : Default;

    /// <summary>The low and high halves, for replication as two ints.</summary>
    public (int Low, int High) Split() => ((int)(Packed & 0xFFFFFFFFL), (int)(Packed >> 32));

    public static CosmeticLook Join(int low, int high) => new(((long)high << 32) | (uint)low);
}

/// <summary>A set of unlocked items by bit, as the master's signed ticket carries it.</summary>
public sealed class CosmeticUnlocks
{
    private readonly byte[] _bits;

    public CosmeticUnlocks(byte[]? bits = null)
    {
        _bits = bits ?? new byte[(CosmeticCatalog.MaxBit + 8) / 8];
    }

    public static CosmeticUnlocks None => new();

    /// <summary>Every item, for a server without a master: nothing is earned there, so nothing is locked.</summary>
    public static CosmeticUnlocks All { get; } = Of(CosmeticCatalog.All.Select(i => i.Id));

    public static CosmeticUnlocks Of(IEnumerable<string> ids)
    {
        var u = new CosmeticUnlocks();
        foreach (string id in ids)
        {
            if (CosmeticCatalog.Find(id) is { Free: false } item)
            {
                u._bits[item.Bit / 8] |= (byte)(1 << (item.Bit % 8));
            }
        }

        return u;
    }

    public bool Has(CosmeticItem item) => item.Free || item.Bit / 8 < _bits.Length && (_bits[item.Bit / 8] & (1 << (item.Bit % 8))) != 0;

    /// <summary>The bytes up to the last set one (what the ticket stores).</summary>
    public byte[] ToBytes()
    {
        int length = _bits.Length;
        while (length > 0 && _bits[length - 1] == 0)
        {
            length--;
        }

        return _bits.AsSpan(0, length).ToArray();
    }
}
