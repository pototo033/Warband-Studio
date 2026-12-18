using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WarbandStudio.Packfile;
using WarbandStudio.Ui.Services;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    [Fact]
    public async Task TechnologyRestrictionsRoundTrip()
    {
        const string nodes="technology_nodes_tables", tech="unit_upgrade_to_tech_requirements_tables";
        var game=Path.Combine(_settings.GameDir,"data","db.pack");
        List<(string,byte[])> files=[];
        using(var db=PackArchive.Open(game))
            foreach(var e in db.VisibleEntries) files.Add((e.Path,db.ReadDecoded(e)));
        files.Add(("db/"+nodes+"/data__",Table(nodes,new Dictionary<string,object>{
            ["key"]="n",["technology_key"]="test_tech",["technology_node_set"]="emp",["tier"]=2,["indent"]=3})));
        PackWriter.WriteNew(game,files);
        await OpenGroupFixture();
        var selection=_backend.ReadTechnology("r");
        Assert.Equal("u",Assert.Single(selection.Before).Key);
        Assert.Equal("u",Assert.Single(selection.After).Key);
        var node=Assert.Single(selection.Tree.Nodes);
        Assert.Equal((2,3,0),(node.Tier,node.Indent,node.X));
        Assert.Throws<InvalidDataException>(()=>_backend.SetTechnology(selection,["missing"]));
        Assert.True(_backend.SetTechnology(_backend.ReadTechnology("r"),["test_tech"]));
        Assert.True(_backend.Undo());
        Assert.Empty(_backend.ReadTechnology("r").Selected);
        Assert.True(_backend.Redo());
        var output=Path.Combine(_root,"tech.pack");
        _backend.Export(output);
        await _backend.OpenPackAsync(output);
        var saved=_backend.ReadTechnology("r");
        Assert.Equal("test_tech",Assert.Single(saved.Selected));
        Assert.True(_backend.SetTechnology(saved,[]));
        var clean=Path.Combine(_root,"clean.pack");
        _backend.Export(clean);
        using var check=PackArchive.Open(clean);
        Assert.Empty(TableFiles.ReadConcat(check,tech,_schema)?.Rows??[]);
    }

    [Fact]
    public Task TechnologyPickerSwitchesTreesAndShowsExistingChoices()=>OnCostPickerSta(()=>
    {
        var tree=new TechTree([new("n","a","火药","介绍","帝国",1,1,0,0),new("m","b","造船","","海岸",2,2,0,0)],[]);
        var w=new TechnologyWindow(new(default,"r",tree,["a"],["b"]));
        Assert.Equal(2,w.Trees.Items.Count);
        Assert.Contains("介绍",w.Detail.Text);
        w.Search.Text="造船";
        Assert.Equal(1,w.Results.Items.Count);
        w.Results.SelectedIndex=0;
        Assert.Equal("海岸",w.TreeTitle.Text);
        Assert.Contains("a",w.Wanted);
        w.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task TechnologyHoverReturnsToLastClick()=>OnCostPickerSta(()=>
    {
        var tree=new TechTree([new("n","a","冶炼","甲","帝国",0,0,0,0),
            new("m","b","火药","乙","帝国",1,0,0,0),new("s","c","造船","丙","海岸",0,0,0,0)],[]);
        var w=new TechnologyWindow(new(default,"r",tree,[],[]));
        Button Card(string key)=>w.Board.Children.OfType<Button>().Single(b=>((TechNode)b.Tag).Key==key);
        void Hover(string key,RoutedEvent evt)=>Card(key).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=evt});
        Card("b").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Hover("b",Mouse.MouseLeaveEvent);
        Hover("a",Mouse.MouseEnterEvent);
        Assert.Contains("冶炼",w.Detail.Text);
        Hover("a",Mouse.MouseLeaveEvent);
        Assert.Contains("火药",w.Detail.Text);
        Assert.Equal("b",Assert.Single(w.Wanted));
        foreach(var title in new[]{"海岸","帝国"})
            w.Trees.Items.Cast<Button>().Single(b=>(string)b.Content==title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Contains("火药",w.Detail.Text);
        Hover("a",Mouse.MouseEnterEvent);
        Card("a").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Hover("a",Mouse.MouseLeaveEvent);
        Assert.Contains("冶炼",w.Detail.Text);
        Assert.Equal(2,w.Wanted.Count);
        w.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task TechnologyPreviewAndDropdownDoNotRunAway()=>OnCostPickerSta(async ()=>
    {
        var tree=new TechTree(Enumerable.Range(0,48).Select(i=>
            new TechNode($"id{i}",$"key{i}","科技","","树"+i.ToString("D2"),0,0,0,0)).ToList(),[]);
        var image=Path.Combine(_root,"card.png");
        File.WriteAllBytes(image,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var w=new TechnologyWindow(new(default,"r",tree,[],[]){
            Before=[new("a","勇士",image),new("b","长戟勇士",null)],After=[new("c","神选者",image)]})
            {ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
        w.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.True(Grid.GetRow(w.AfterCard)<Grid.GetRow(w.BeforeCard));
        Assert.NotNull(w.AfterCard.Children.OfType<Image>().Single().Source);
        Assert.Equal("神选者",w.AfterCard.Children.OfType<TextBlock>().Last().Text);
        Assert.Equal("勇士",w.BeforeCard.Children.OfType<TextBlock>().Last().Text);
        w.BeforeCard.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Last()
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("长戟勇士",w.BeforeCard.Children.OfType<TextBlock>().Last().Text);
        w.TreeButton.IsChecked=true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var viewer=w.TreeScroll;
        Assert.True(w.TreePopup.IsOpen);
        Assert.True(viewer.ScrollableHeight>500);
        viewer.ScrollToVerticalOffset(650);
        viewer.UpdateLayout();
        var before=viewer.VerticalOffset;
        viewer.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,0,-120){RoutedEvent=Mouse.PreviewMouseWheelEvent});
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(before+70,viewer.VerticalOffset,1);
        await Task.Delay(450);
        Assert.Equal(before+70,viewer.VerticalOffset,1);
        Assert.Equal("树00",w.TreeTitle.Text);
        ((Button)w.Trees.Items[23]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("树23",w.TreeTitle.Text);
        Assert.False(w.TreePopup.IsOpen);
        w.Close();
    });

    [Fact]
    public void LocalGameTechnologyData()
    {
        if(Environment.GetEnvironmentVariable("STUDIO_TECH_GAME") is not { } path)return;
        var backend=new Backend(new AppSettings{GameDir=path},ValidateFixturePack);
        var tree=backend.LoadTechnologyTree();
        Assert.True(tree.Nodes.Count>1000);
        Assert.NotEmpty(tree.Links);
        Assert.Contains(tree.Nodes,n=>n.Y!=0||n.X!=0);
        var named=tree.Nodes.Count(n=>n.Name!=n.Key);
        var descriptions=tree.Nodes.Count(n=>n.Description.Length>0);
        Assert.True(named>1000 && descriptions>0,$"names={named} descriptions={descriptions}");
    }
}
