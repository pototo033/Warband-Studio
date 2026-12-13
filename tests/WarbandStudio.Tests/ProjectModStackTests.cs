using WarbandStudio.Pack;

namespace WarbandStudio.Tests;

public sealed class ProjectModStackTests
{
    [Fact]
    public void OrderedStacksMigrateReferencesKeepPathsAndPersistMergeAndDockPreferences()
    {
        var root=Path.Combine(Path.GetTempPath(),"m1_"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root,"project.json"),"{\"Name\":\"legacy\",\"ReferencePacks\":[\"mods/a.pack\"]}");
            var info=ProjectStore.Load(root);Assert.Equal(info.ReferencePacks,info.AddonMods);
            Assert.True(ProjectStore.AddBaseMod(info,root,Path.Combine(root,"mods","base1.pack")));
            ProjectStore.AddBaseMod(info,root,Path.Combine(root,"mods","base2.pack"));
            Assert.True(ProjectStore.MoveBaseMod(info,root,"mods/base2.pack",0));Assert.EndsWith("base2.pack",info.BaseMods[0]);
            ProjectStore.AddAddonMod(info,root,"mods/b.pack");ProjectStore.MoveAddonMod(info,root,"mods/b.pack",0);
            ProjectStore.SetAddonMerged(info,root,"mods/b.pack",true);info.ArmoryDockMode="Floating";ProjectStore.Save(root,info);
            var loaded=ProjectStore.Load(root);Assert.Equal("Floating",loaded.ArmoryDockMode);Assert.Single(loaded.MergedAddonMods);
            ProjectStore.AddBaseMod(loaded,root,"mods/b.pack");Assert.DoesNotContain("mods/b.pack",loaded.AddonMods);Assert.Empty(loaded.MergedAddonMods);
            ProjectStore.AddAddonMod(loaded,root,"mods/b.pack");Assert.DoesNotContain("mods/b.pack",loaded.BaseMods);
            ProjectStore.RemoveReferencePack(loaded,root,"mods/b.pack");Assert.Empty(loaded.MergedAddonMods);Assert.Single(loaded.AddonMods);
            Directory.CreateDirectory(ProjectStore.CacheDirOf(root));File.WriteAllText(Path.Combine(ProjectStore.CacheDirOf(root),"bad.pack"),"not a pack");
            Assert.Empty(ProjectStore.PacksIn(root));
            loaded.PackDir=".cache";ProjectStore.Save(root,loaded);Assert.Empty(ProjectStore.PacksIn(root));
        }
        finally {Directory.Delete(root,true);}
    }
    [Fact]
    public async Task ReferenceRoleIsLazyAndLegacyBooleanPreservesBaseRole()
    {
        var session=new PackSession(null);session.OpenReference(Path.Combine(Path.GetTempPath(),"not-opened.pack"),PackRole.BaseMod);
        Assert.True(session.IsOpen);Assert.True(session.IsUnitPack);session.IsUnitPack=true;Assert.Equal(PackRole.BaseMod,session.Role);
        session.IsUnitPack=false;Assert.Equal(PackRole.Editable,session.Role);session.IsUnitPack=true;Assert.Equal(PackRole.AddonMod,session.Role);
        await session.CloseAsync();Assert.False(session.IsOpen);
    }
}
