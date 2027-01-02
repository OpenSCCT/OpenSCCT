namespace OpenScct.Project;

/// <summary>The Unreal Engine edition as players see it. An engine upgrade changes only the version here.</summary>
internal static class UnrealEdition
{
    public const string EngineVersion = "5.9";
    public const string Name = "OpenSCCT Unreal " + EngineVersion;
}

/// <summary>Shared source compiled into each app; no application or simulation dependencies.</summary>
internal static class ProjectLinks
{
    public const string Repository = "https://github.com/OpenSCCT/OpenSCCT";
    public const string Website = "https://master.lumbridge.co.uk";
}
