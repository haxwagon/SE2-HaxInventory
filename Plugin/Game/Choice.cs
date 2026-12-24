using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;

namespace HaxInventory.Game;

internal sealed partial class BlockSection
{
    static int Common<T>(IEnumerable<T> items,Func<T,int> value){
        int? first=null;
        foreach(var item in items){
            int next=value(item);
            if(first.HasValue && first.Value!=next)return -1;
            first=next;
        }
        return first??-1;
    }

    // The game's MethodButton theme imposes a width that can exceed its grid cell.
    // Give each segment its own measured template and keep the entire row bounded.
    internal static class TerminalRow
    {
        // First use comes from panel construction on the UI thread.
        static TerminalRow(){}
        static readonly IBrush Slate=Brush.Parse("#001D29"), Edge=Brush.Parse("#66848B"),
            Ink=Brush.Parse("#BED6D9"), Hover=Brush.Parse("#335560");
        internal static readonly IBrush Selected=Brush.Parse("#94AEB5");
        // SE2's Avalonia backend clips to bounds only. Draw the cut corners
        // directly on a canvas so the path cannot enlarge its parent during measure.
        static Canvas Plate(double cut,IBrush? fill=null){
            var shape=new Avalonia.Controls.Shapes.Path();
            if(fill!=null)shape.Fill=fill;
            else shape[!Avalonia.Controls.Shapes.Shape.FillProperty]=new TemplateBinding(Button.BackgroundProperty);
            var canvas=new Canvas{IsHitTestVisible=false,Children={shape}};
            canvas.SizeChanged+=(_,e)=>{
                double w=e.NewSize.Width,h=e.NewSize.Height;
                double k=Math.Min(cut,Math.Min(w,h)/2);
                if(k<=0)return;
                var outline=new StreamGeometry();
                using(var path=outline.Open()){
                    path.BeginFigure(new Point(k,0),true);
                    path.LineTo(new Point(w-k,0));path.LineTo(new Point(w,k));
                    path.LineTo(new Point(w,h-k));path.LineTo(new Point(w-k,h));
                    path.LineTo(new Point(k,h));path.LineTo(new Point(0,h-k));
                    path.LineTo(new Point(0,k));path.EndFigure(true);
                }
                shape.Data=outline;
            };
            return canvas;
        }
        internal static Grid Add(Panel parent,TextBlock label,Control control){
            var row=new Grid{ColumnDefinitions=new ColumnDefinitions("44*,56*"),MinHeight=40,
                Margin=new Thickness(3,3,15,3),ClipToBounds=true};
            label.FontSize=21;label.Foreground=Ink;label.TextWrapping=TextWrapping.NoWrap;
            label.VerticalAlignment=VerticalAlignment.Center;
            var name=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Child=label,
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
            row.Children.Add(name);
            control.HorizontalAlignment=HorizontalAlignment.Stretch;
            control.VerticalAlignment=VerticalAlignment.Center;
            control.MinWidth=0;
            Grid.SetColumn(control,1);
            row.Children.Add(control);parent.Children.Add(row);
            return row;
        }
        internal static Grid Add(Panel parent,string title,Control control)=>Add(parent,new TextBlock{Text=title},control);
        internal static Control Frame(Control child){
            var inner=Plate(4,Slate);
            inner.Margin=new Thickness(1);
            child.Margin=new Thickness(3);
            return new Panel{Height=40,ClipToBounds=true,Children={Plate(5,Edge),inner,child}};
        }
        internal static Button ActionButton(string text,Action run,bool segment=false){
            var button=new Button{Content=text,Width=double.NaN,Height=double.NaN,MinHeight=segment?0:36,MinWidth=0,
                HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,
                Margin=segment?default:new Thickness(0,2,6,2),Padding=default,ClipToBounds=true,
                FontSize=segment?21:18,Foreground=Brushes.White,Background=segment?Brushes.Transparent:Slate};
            button.Template=new FuncControlTemplate<Button>((b,scope)=>{
                var content=new ContentPresenter{
                    HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
                    [!ContentPresenter.ContentProperty]=new TemplateBinding(ContentControl.ContentProperty)
                };
                Control face;
                if(b.Content is Control){
                    content.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    face=content;
                }else{
                    face=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
                        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Child=content};
                }
                face.Margin=segment?new Thickness(3,0):new Thickness(12,5);
                var surface=new Panel{ClipToBounds=true,Background=Brushes.Transparent};
                if(!segment)surface.Children.Add(Plate(5,Edge));
                var plate=Plate(segment?3:4);
                if(!segment)plate.Margin=new Thickness(1);
                surface.Children.Add(plate);
                surface.Children.Add(face);
                return surface;
            });
            button.PropertyChanged+=(_,e)=>{
                if(e.Property==InputElement.IsEffectivelyEnabledProperty)button.Opacity=button.IsEffectivelyEnabled?1:.52;
            };
            button.PointerEntered+=(_,_)=>{if(button.Background==Slate||button.Background==Brushes.Transparent)button.Background=Hover;};
            button.PointerExited+=(_,_)=>{if(button.Background==Hover)button.Background=segment?Brushes.Transparent:Slate;};
            button.Click+=(_,_)=>Guard(run);
            return button;
        }
    }

    // Keep the original choice indices for both mixed and single selection commands.
    internal sealed class Choice
    {
        readonly TextBlock caption;
        readonly string title;
        readonly Button[] segments;
        readonly ComboBox? list;
        readonly string[] names;
        bool syncing;
        int current=int.MinValue;
        public Grid Row {get;}
        public Choice(Panel parent,string title,string[] names,Action<int> choose){
            this.title=title;this.names=names;
            caption=new TextBlock();
            segments=new Button[names.Length];
            Control options;
            if(names.Length>3){
                list=new ComboBox{ItemsSource=names,SelectedIndex=-1,PlaceholderText="Mixed",MinWidth=0,FontSize=20};
                list.SelectionChanged+=(_,_)=>{
                    if(syncing||list.SelectedIndex<0)return;
                    int index=list.SelectedIndex;
                    Guard(()=>choose(index));
                    current=int.MinValue;
                };
                options=list;
            }else{
                bool offFirst=names is ["On","Off"];
                var cells=new Grid{ColumnDefinitions=new ColumnDefinitions(string.Join(",",names.Select(_=>"*"))),ClipToBounds=true};
                for(int i=0;i<names.Length;i++){
                    int index=i;
                    var button=segments[i]=TerminalRow.ActionButton(names[i],()=>choose(index),true);
                    Grid.SetColumn(button,offFirst?1-i:i);cells.Children.Add(button);
                }
                options=TerminalRow.Frame(cells);
            }
            Row=TerminalRow.Add(parent,caption,options);
            Show(-1);
        }
        public void Show(int value){
            if(value==current)return;
            current=value;
            caption.Text=value==-1?title+" · Mixed":title;
            if(list!=null){
                syncing=true;
                try{list.SelectedIndex=value;}finally{syncing=false;}
                return;
            }
            for(int i=0;i<segments.Length;i++){
                segments[i].Background=i==value?TerminalRow.Selected:Brushes.Transparent;
                segments[i].FontWeight=i==value?FontWeight.SemiBold:FontWeight.Normal;
            }
        }
    }
}
