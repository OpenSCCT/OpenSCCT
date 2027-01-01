using System.Text.Json.Serialization;

namespace OpenScct.Maps;

/// <summary>
/// One file of a downloadable map: its path at the catalogue's commit of SCCT-Maps (or
/// <c>releases/download/&lt;tag&gt;/&lt;name&gt;</c>), its place in the downloaded maps folder
/// (<c>Packages/Maps/ShipD.sdc</c>), Git blob SHA-1 and size.
/// </summary>
public sealed record MapFile(
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("path")] string Destination,
    [property: JsonPropertyName("hash")] string Hash,
    [property: JsonPropertyName("size")] long Size);
