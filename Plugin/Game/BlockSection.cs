using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel.Views;
using Keen.VRage.Multiplayer.SecureIds;
using SE2Core;

namespace HaxInventory.Game;

// The stock block inspector creates its property list asynchronously. Wait for
// the model actually being inspected to agree with the resolved selection.
[FeatureDeclarations]
internal sealed partial class BlockSection
{
    static readonly ConditionalWeakTable<BlockControlsScreen,BlockSection> Hosts=new();
    static FieldInfo? inspected,pending;
    static Feature feature=null!;
    internal static bool Available=>feature?.On==true;
    readonly BlockControlsScreen screen;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    readonly Border slot=new(){IsVisible=false,Margin=new Thickness(0,0,0,14)};
    ControlPanelEntityViewModel[]? selected;
    static void Guard(Action action)=>feature.Run(action);

    public static void Declare()
    {
        feature=Feature.Define("HaxInventory block controls",f=>{
            inspected=f.NeedField(typeof(ControlPanelViewModel),"_inspectedBlocks");
            pending=f.NeedField(typeof(ControlPanelViewModel),"_pendingSelectionChanges");
            f.Postfix(typeof(BlockControlsScreen),"OnDataContextChanged",typeof(BlockSection),nameof(Watch));
        });
    }
    static void Watch(BlockControlsScreen __instance)
    {
        try { WatchCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(BlockSection), nameof(Watch), failure); }
    }

    static void WatchCore(BlockControlsScreen __instance)
    {
        if(__instance.DataContext is ControlPanelViewModel)
            Hosts.GetValue(__instance,v=>new BlockSection(v));
    }
    BlockSection(BlockControlsScreen view)
    {
        screen=view;
        timer.Tick+=(_,_)=>Guard(Update);
        view.AttachedToVisualTree+=(_,_)=>timer.Start();
        view.Loaded+=(_,_)=>timer.Start();
        view.DetachedFromVisualTree+=(_,_)=>{timer.Stop();Guard(Clear);};
        if(view.IsLoaded)timer.Start();
    }
    List<ControlPanelEntityViewModel>? Read()
    {
        if(!screen.IsEffectivelyVisible || screen.DataContext is not ControlPanelViewModel vm ||
            vm.BlockTerminalSelection.Count!=1 || pending!.GetValue(vm) is not 0 ||
            inspected!.GetValue(vm) is not List<ControlPanelEntityViewModel> {Count:1} shown ||
            shown[0].VisualsDetailModel?.BlockDefinition?.Guid is not {} guid || !CargoScan.IsManager(guid))return null;
        return shown;
    }
    bool Matches()=>selected!=null && Read() is {} shown && selected.SequenceEqual(shown);
    void Clear()
    {
        Disconnect();
        selected=null;
        slot.Child=null;
        slot.IsVisible=false;
    }
    void Update()
    {
        var item=Read();
        if(item==null ? selected!=null : selected==null || !selected.SequenceEqual(item))
        {
            Clear();
            if(item==null || screen.Content is not Grid grid)return;
            var scroll=grid.Children.OfType<ScrollViewer>().FirstOrDefault(s=>Grid.GetRow(s)==4);
            if(scroll==null)return;
            if(scroll.Content is ItemsControl stock){
                var wrapper=new StackPanel{Tag="Hax.BlockControls"};
                scroll.Content=null;
                wrapper.Children.Add(stock);
                scroll.Content=wrapper;
            }
            if(scroll.Content is not StackPanel {Tag:"Hax.BlockControls"} host)return;
            if(!host.Children.Contains(slot))host.Children.Insert(0,slot);
            selected=item.ToArray();
            slot.Child=Create(selected[0].Model.EntityId);
            slot.IsVisible=true;
            scroll.Offset=default;
            Log.Write($"Control Panel opened for {selected.Length} blocks");
        }
        if(selected!=null)Refresh();
    }
    static TextBlock Label(string text,int size=16)=>new(){
        Text=text,FontSize=size,Foreground=Brush.Parse("#DDECF6"),TextWrapping=TextWrapping.Wrap
    };
    static Button Command(string text,Action run)
    {
        var button=new Button{Name="MethodButton",Content=text,Margin=new Thickness(0,2,6,2),MinWidth=92,MinHeight=36,
            HorizontalContentAlignment=HorizontalAlignment.Center};
        button.Click+=(_,_)=>Guard(run);
        return button;
    }
}
