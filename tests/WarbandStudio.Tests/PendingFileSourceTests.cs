using WarbandStudio.Pack;
using WarbandStudio.Packfile;

namespace WarbandStudio.Tests;

public sealed class PendingFileSourceTests
{
    [Fact]
    public void ChainReadsUndeletedSourcesAndLastReplacementWinsWithoutDependingOnOrder()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pack");
        try
        {
            PackWriter.WriteNew(path, [("ui/a.png", new byte[] { 1 }), ("ui/b.png", new byte[] { 2 })]);
            using var original = PackArchive.Open(path);
            var resolver = new PendingFileSources(original,
                [("ui/target.png", "ui/a.png"), ("ui/target.png", "ui/staged.png"), ("ui/staged.png", "ui/b.png")]);
            Assert.Equal(new byte[] { 2 }, resolver.Read("ui\\target.png"));
            using var hidden = PackArchive.OpenView(path, new Dictionary<string, byte[]>(), ["ui\\b.png"]);
            Assert.Null(hidden.Find("ui/b.png"));
            Assert.Equal(new byte[] { 2 }, resolver.Read("ui/target.png"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void CyclesFailExplicitlyAndOverlayBytesBeatTheOriginal()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pack");
        try
        {
            PackWriter.WriteNew(path, [("a", new byte[] { 1 })]); using var original = PackArchive.Open(path);
            var cycle = new PendingFileSources(original, [("a", "b"), ("b", "a")]);
            Assert.Throws<InvalidDataException>(() => cycle.Read("a"));
            var overlay = new PendingFileSources(original, [("target", "a")], new Dictionary<string, byte[]> { ["a"] = [3] });
            Assert.Equal(new byte[] { 3 }, overlay.Read("target"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void PanelArtParserSkipsMasksBeforeTheBackgroundReference()
    {
        const string xml = """
            <root><hierarchy><holder_tab_EMP><button_toggle_tab_emp/></holder_tab_EMP></hierarchy>
            <component_image this="mask" imagepath="ui/mask.png"/>
            <component_image this="bg" imagepath="ui/skins/default/warband_upgrades/background_images_custom.png"/>
            <emp name="emp"><image componentimage="mask"/><image componentimage="bg"/></emp></root>
            """;
        Assert.Equal("background_images_custom.png", TwuiTabs.Parse(xml)["EMP"].BgFile);
    }
}
