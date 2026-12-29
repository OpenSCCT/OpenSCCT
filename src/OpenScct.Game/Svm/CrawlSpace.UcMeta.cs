using OpenScct.Core.Engine;
using OpenScct.Core.Uc;

namespace OpenScct.Game.Svm;

public sealed partial class CrawlSpace
{
    public override UcClassInfo GetUcClass() => UcMeta.Class;

    /// <summary>Metadata of Svm.CrawlSpace, written by hand as Svm.Conveyor's is: the class is OpenSCCT's own.</summary>
    public static new class UcMeta
    {
        private const UcPropertyFlags Edit = (UcPropertyFlags)0x00000001u;
        private const string Category = "CrawlSpace";

        public static readonly UcClassInfo Class = new(
            "Svm.CrawlSpace",
            typeof(CrawlSpace),
            Actor.UcMeta.Class,
            (UcClassFlags)0x00000212u,
            null,
            0,
            static () => new CrawlSpace(),
            [
                Prop("Length"),
                Prop("Width"),
                Prop("Height"),
                new("bAnywhere", "bool", UcPropertyKind.Bool, Edit, 1, Category, 0, 0, -1, handWritten: true),
            ],
            [],
            [],
            null);

        private static UcPropertyInfo Prop(string name) =>
            new(name, "float", UcPropertyKind.Float, Edit, 1, Category, 0, 0, -1, handWritten: true);
    }
}
