using WarbandStudio.Pack;

namespace WarbandStudio.Tests;

public sealed class ProjectSessionTests
{
    [Fact]
    public void LegacyInventoryRestoresOnlyLastDocumentAndExplicitEmptyStaysEmpty()
    {
        var root = Path.Combine(Path.GetTempPath(), "project_session_" + Guid.NewGuid().ToString("N"));
        var info = new ProjectInfo { Packs = ["packs/a.pack", "packs/b.pack"], LastPack = "packs/b.pack" };
        Assert.Equal(["packs/b.pack"], ProjectStore.SessionPacks(root, info));
        info.OpenPacks = [];
        Assert.Empty(ProjectStore.SessionPacks(root, info));
        info.OpenPacks = ["packs/a.pack", "packs/b.pack", "packs/export.pack"];
        Assert.Equal(["packs/a.pack", "packs/b.pack"], ProjectStore.SessionPacks(root, info));
        info.Packs.Add("../another/packs/foreign.pack"); info.OpenPacks.Add("../another/packs/foreign.pack");
        Assert.Equal(2, ProjectStore.SessionPacks(root, info).Count);
    }
}
