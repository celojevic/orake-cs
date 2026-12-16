using System.Buffers.Binary;
using Orake.Common.Storage;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// Stores redeem codes as <c>&lt;dataDir&gt;/codes/Code{slot}.dat</c>, byte-compatible with the VB6 main server,
/// so an existing data folder can be used as-is.
/// </summary>
public sealed class LegacyFileRedeemCodeStore : InMemoryRedeemCodeStore
{
    private readonly LegacyFileLayout _layout;

#if !NETFRAMEWORK
    public LegacyFileRedeemCodeStore(string dataDirectory, int capacity)
        : this(new LegacyFileLayout(dataDirectory), capacity)
    {
    }
#endif

    public LegacyFileRedeemCodeStore(LegacyFileLayout layout, int capacity)
        : base(capacity)
    {
        _layout = layout;
    }

    protected override async Task LoadAsync(Action<int, RedeemCode> setSlot, CancellationToken cancellationToken)
    {
        for (var slot = 1; slot <= Capacity; slot++)
        {
            var path = GetPath(slot);
            if (_layout.Files.Exists(path))
            {
                setSlot(slot, LegacyRedeemCodeFile.Parse(await _layout.Files.ReadAllBytesAsync(path, cancellationToken)));
            }
        }
    }

    protected override Task PersistAsync(int slot, RedeemCode code, CancellationToken cancellationToken) =>
        _layout.Files.WriteAllBytesAsync(GetPath(slot), LegacyRedeemCodeFile.Serialize(code), cancellationToken);

    private string GetPath(int slot) => _layout.Combine("codes", $"Code{slot}.dat");
}

/// <summary>
/// VB6 <c>Put #f, , CodeRec</c> layout: Int32 Item, Int32 Value, then the variable-length string as an
/// Int16 length followed by ANSI bytes.
/// </summary>
public static class LegacyRedeemCodeFile
{
    public static RedeemCode Parse(ReadOnlySpan<byte> data)
    {
        // VB6 Get on a short or empty file leaves the remaining fields zeroed.
        var item = data.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(data) : 0;
        var value = data.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4)) : 0;
        var length = data.Length >= 10 ? BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8)) : 0;
        var available = Math.Min(length, Math.Max(0, data.Length - 10));
        var code = available > 0 ? VbString.Ansi.GetString(data.Slice(10, available)) : string.Empty;
        return new RedeemCode(item, value, code);
    }

    public static byte[] Serialize(RedeemCode code)
    {
        var text = VbString.Ansi.GetBytes(code.Code);
        if (text.Length > ushort.MaxValue)
        {
            throw new ArgumentException("Code is too long for the legacy file format.", nameof(code));
        }

        var data = new byte[10 + text.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, code.ItemNum);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), code.ItemValue);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), (ushort)text.Length);
        text.CopyTo(data, 10);
        return data;
    }
}
