using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using WarbandStudio.Ui.Views;
using WarbandStudio.Ui.Services;

namespace WarbandStudio.Ui;

internal partial class TechnologyWindow : Window
{
    private readonly TechSelection state;
    internal HashSet<string> Wanted { get; }
    private readonly Dictionary<string,Button> cards=new();
    private readonly Dictionary<string,TechNode> byKey;
    private TechNode? pinned;
    private readonly Dictionary<string,TechNode> lastChoice=new();
    private static SolidColorBrush Ink(byte r,byte g,byte b)=>new(Color.FromRgb(r,g,b));
    internal TechnologyWindow(TechSelection selection)
    {
        InitializeComponent();
        state=selection;
        Wanted=new(state.Selected);
        byKey=state.Tree.Nodes.GroupBy(n=>n.Key).ToDictionary(g=>g.Key,g=>g.First());
        Route.Text=state.Route;
        ShowSide(BeforeCard,"升级前",state.Before);
        ShowSide(AfterCard,"升级后",state.After);
        Search.ToolTip="跨树搜索名称、介绍或科技 key，选择结果后定位";
        Search.TextChanged+=(_,_)=>{
            var q=Search.Text.Trim();
            Results.Visibility=q.Length==0?Visibility.Collapsed:Visibility.Visible;
            Results.ItemsSource=q.Length==0?null:state.Tree.Nodes.Where(n=>
                (n.Name+" "+n.Key+" "+n.Description+" "+n.Tree).Contains(q,StringComparison.OrdinalIgnoreCase))
                .Select(n=>new Match(n,n.Name+"   ·   "+n.Tree+"   /   "+n.Key)).ToList();
        };
        Results.SelectionChanged+=(_,_)=>{
            if(Results.SelectedItem is Match found){ Search.Clear(); FocusNode(found.Node); }
        };
        // Independent buttons avoid ComboBox pointer capture and edge auto-scrolling.
        foreach(var tree in state.Tree.Nodes.Select(n=>n.Tree).Distinct().Order())
        {
            var button=new Button {Content=tree,ToolTip=tree,HorizontalContentAlignment=HorizontalAlignment.Left,
                HorizontalAlignment=HorizontalAlignment.Stretch,Height=33,Margin=new Thickness(0,1,0,1)};
            button.Click+=(_,_)=>{TreeButton.IsChecked=false; SelectTree(tree);};
            Trees.Items.Add(button);
        }
        TreePopup.Opened+=(_,_)=>{
            TreeButton.IsHitTestVisible=false;
            TreeScroll.UpdateLayout();
            var index=Trees.Items.Cast<Button>().ToList().FindIndex(b=>(string)b.Content==TreeTitle.Text);
            TreeScroll.ScrollToVerticalOffset(Math.Max(0,index*35-140));
        };
        TreePopup.Closed+=(_,_)=>TreeButton.IsHitTestVisible=true;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape && TreePopup.IsOpen){TreeButton.IsChecked=false;e.Handled=true;}
        };
        Board.LayoutTransform=new ScaleTransform(Zoom.Value,Zoom.Value);
        Zoom.ValueChanged+=(_,_)=>Board.LayoutTransform=new ScaleTransform(Zoom.Value,Zoom.Value);
        var first=state.Tree.Nodes.FirstOrDefault(n=>Wanted.Contains(n.Key)||state.Locked.Contains(n.Key))??state.Tree.Nodes.First();
        SelectTree(first.Tree);
        Loaded+=(_,_)=>FocusNode(first);
        RefreshSelection();
    }
    private void SelectTree(string tree)
    {
        if(TreeTitle.Text==tree && cards.Count>0)return;
        TreeTitle.Text=tree;
        foreach(Button button in Trees.Items)
            button.Foreground=(string)button.Content==tree?Ink(255,216,144):Brushes.WhiteSmoke;
        Draw();
    }

    private void TreeWheel(object sender,MouseWheelEventArgs e)
    {
        TreeScroll.ScrollToVerticalOffset(TreeScroll.VerticalOffset-70.0*e.Delta/120);
        e.Handled=true;
    }

    private static void ShowSide(Grid host,string title,TechUnit[] units)
    {
        if(units.Length==0)return;
        host.RowDefinitions.Add(new(){Height=GridLength.Auto});
        host.RowDefinitions.Add(new());
        host.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var header=new DockPanel{Margin=new Thickness(0,2,0,6)};
        var caption=new TextBlock{Foreground=Ink(229,190,120),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var image=new Image{MaxHeight=194,Stretch=Stretch.Uniform};
        var fallback=new TextBlock{Text="暂无兵牌",Foreground=Brushes.LightSlateGray,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var name=new TextBlock{TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,
            MaxHeight=39,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(2,6,2,2)};
        host.Children.Add(header);
        Grid.SetRow(image,1);host.Children.Add(image);
        Grid.SetRow(fallback,1);host.Children.Add(fallback);
        Grid.SetRow(name,2);host.Children.Add(name);
        var index=0;
        void Show(int i)
        {
            index=(i+units.Length)%units.Length;
            var unit=units[index];
            caption.Text=units.Length>1?$"{title} {index+1}/{units.Length}":title;
            name.Text=unit.Name;
            image.Source=ArtThumbnail.Read(unit.ImagePath,160);
            fallback.Visibility=image.Source==null?Visibility.Visible:Visibility.Collapsed;
            image.ToolTip=name.ToolTip=unit.Name+"\n"+unit.Key;
        }
        if(units.Length>1)
        {
            foreach(var step in new[]{-1,1})
            {
                var button=new Button{Content=step<0?"‹":"›",Width=24,Padding=new Thickness(0,2,0,2)};
                button.Click+=(_,_)=>Show(index+step);
                DockPanel.SetDock(button,step<0?Dock.Left:Dock.Right);
                header.Children.Add(button);
            }
        }
        header.Children.Add(caption);
        Show(0);
    }

    private record Match(TechNode Node,string Label);
    private void Pin(TechNode n)
    {
        pinned=n;
        lastChoice[n.Tree]=n;
        Preview(n);
    }
    private void Preview(TechNode n)
    {
        Detail.Text=$"{n.Name}\n{n.Key}\n\n{(n.Description.Length>0?n.Description:"原版未提供介绍")}\n\n列 {n.Tier} · 行 {n.Indent} · 偏移 ({n.X}, {n.Y})";
    }
    private void FocusNode(TechNode n)
    {
        SelectTree(n.Tree);
        Pin(n);
        if(cards.TryGetValue(n.Id,out var card)){ Viewport.UpdateLayout(); card.BringIntoView(); card.Focus(); }
    }
    private void Draw()
    {
        Board.Children.Clear(); cards.Clear();
        Viewport.ScrollToHome();
        var nodes=state.Tree.Nodes.Where(n=>n.Tree==TreeTitle.Text).ToList();
        if(nodes.Count==0)return;
        var left=nodes.Min(n=>n.Tier*188+n.X);
        var top=nodes.Min(n=>n.Indent*92+n.Y);
        var boxes=new Dictionary<string,Rect>();
        foreach(var n in nodes)
        {
            var box=new Rect(22+n.Tier*188+n.X-left,22+n.Indent*92+n.Y-top,152,66);
            while(boxes.Values.Any(b=>b.IntersectsWith(box)))box.Y+=74;
            boxes[n.Id]=box;
            var card=new Button{Width=box.Width,Height=box.Height,Tag=n,ToolTip=n.Name+"\n"+n.Key,
                Content=new TextBlock{TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,MaxHeight=48}};
            card.MouseEnter+=(_,_)=>Preview(n);
            card.MouseLeave+=(_,_)=>{ if(pinned!=null) Preview(pinned); };
            card.Click+=(_,_)=>{
                Pin(n);
                if(!Wanted.Remove(n.Key)&&!state.Locked.Contains(n.Key))Wanted.Add(n.Key);
                RefreshSelection();
            };
            cards[n.Id]=card;
            Canvas.SetLeft(card,box.X); Canvas.SetTop(card,box.Y);
        }
        Board.Width=boxes.Values.Max(b=>b.Right)+24;
        Board.Height=boxes.Values.Max(b=>b.Bottom)+24;
        foreach(var (parent,child) in state.Tree.Links)
        {
            if(!boxes.TryGetValue(parent,out var a)||!boxes.TryGetValue(child,out var b))continue;
            double x=a.X+76,y=a.Y+33,u=b.X+76,v=b.Y+33,mid=(x+u)/2;
            Board.Children.Add(new System.Windows.Shapes.Polyline{Stroke=Ink(78,104,131),StrokeThickness=2,
                Points=new PointCollection{new(x,y),new(mid,y),new(mid,v),new(u,v)},IsHitTestVisible=false});
        }
        foreach(var c in cards.Values)Board.Children.Add(c);
        Pin(lastChoice.GetValueOrDefault(TreeTitle.Text)
            ??nodes.FirstOrDefault(n=>Wanted.Contains(n.Key)||state.Locked.Contains(n.Key))??nodes[0]);
        RefreshSelection();
    }
    private void RefreshSelection()
    {
        foreach(var c in cards.Values)
        {
            var n=(TechNode)c.Tag;
            bool locked=state.Locked.Contains(n.Key),active=Wanted.Contains(n.Key)||locked;
            c.Background=active?Ink(50,77,88):Ink(32,42,55);
            c.Foreground=active?Ink(255,216,144):Brushes.WhiteSmoke;
            c.BorderBrush=active?Ink(220,179,101):Ink(67,84,104);
            ((TextBlock)c.Content).Text=(active?"✓ ":"")+n.Name;
        }
        Chips.Children.Clear();
        Count.Text=$"本包 {Wanted.Count} 项  ·  继承 {state.Locked.Count} 项";
        foreach(var key in Wanted.Union(state.Locked).Order())
        {
            var n=byKey.GetValueOrDefault(key);
            var row=new DockPanel{Margin=new Thickness(0,2,0,3)};
            if(Wanted.Contains(key))
            {
                var remove=new Button{Content="×",ToolTip="移除本包限制"};
                remove.Click+=(_,_)=>{Wanted.Remove(key);RefreshSelection();};
                DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);
            }
            var label=new Button{ToolTip=key,Content=new TextBlock{Text=(state.Locked.Contains(key)?"[继承] ":"")+(n?.Name??key),TextWrapping=TextWrapping.Wrap}};
            label.Click+=(_,_)=>{if(n!=null){Search.Clear();FocusNode(n);}};
            row.Children.Add(label);Chips.Children.Add(row);
        }
    }
    private void Locate(object sender,RoutedEventArgs e){if(pinned!=null){Search.Clear();FocusNode(pinned);}}
    private void Clear(object sender,RoutedEventArgs e){Wanted.Clear();RefreshSelection();}
    private void Apply(object sender,RoutedEventArgs e)=>DialogResult=true;
}
