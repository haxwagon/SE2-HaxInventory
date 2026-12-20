using static HaxInventory.Core.Ink;

namespace HaxInventory.Core;

public sealed record StockLevel(string Name,decimal Amount,decimal Target)
{
    public decimal Ratio=>Amount>=Target?1m:Amount/Target;
    public Ink Color=>Ratio>=1m?Green:Ratio>=.5m?Amber:Red;
    public string Counts=>FormattableString.Invariant($"{Amount:0.##}/{Target:0.##}");
}

public sealed record LightState(bool Fault,bool Running,long Moved,decimal Fill,string Detail,
    StockLevel[] Levels,string[] Tasks,long Seen,string LastScan);

public enum Ink { Green,Amber,Red,Dim,White,Blue }
public readonly record struct PanelRect(Ink Color,float Left,float Bottom,float Right,float Top);

public static class PanelLayout
{
    // Three by five pixel lettering on the glass. Depth tested in block space.
    const string Letters="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-./: +%";
    static readonly string[] Pixels=[
      "25755","65656","34443","65556","74647","74644","34553","55755","72227","11152",
      "55655","44447","57755","57775","75557","65644","75573","65655","74217","72222",
      "55557","55552","55775","55255","55222","71247","75557","26227","71747","71717",
      "55711","74717","34757","71122","75757","75716","00700","00002","11244","02020","00000","02720","51245"];
    public static void Paint(List<PanelRect> batch,bool board,long now,LightState? state)
    {
        batch.Clear();
        void Rect(double x,double y,double w,double h,Ink color){
            if(w>1e-6)batch.Add(new(color,(float)(.125-x-w),(float)(.125+y-h),(float)(.125-x),(float)(.125+y)));
        }
        bool moving=state is {Moved:>0} && now-state.Moved<1500;
        StockLevel[] levels=state?.Levels??[];
        int low=levels.Count(x=>x.Amount<x.Target);
        var capacity=state?.Fill>=.95m?Red:state?.Fill>=.80m?Amber:Green;
        bool warning=low>0 || capacity!=Green;
        var signal=state?.Fault==true || capacity==Red || levels.FirstOrDefault()?.Color==Red?Red:
            warning?Amber:state?.Running==true?Green:Blue;
        if(!board){
            for(int i=0;i<4;i++){
                var color=moving?(i==now/150%4?White:Green):i==0?signal:
                    i==1 && warning?signal:i==2 && state?.Running==true?Green:i==3 && state?.Fault==true?Red:Dim;
                Rect(.023,.078-.037*i,.014,.014,color);
            }
            return;
        }
        void Text(string text,double top,Ink color,double unit=.009,bool right=false){
            double left=right?.564-(text.Length*4-1)*unit:-.566;
            foreach(char ch in text.ToUpperInvariant()){
                int k=Letters.IndexOf(ch);
                if(k>=0)for(int r=0;r<5;r++){
                    int mask=Pixels[k][r]-'0';
                    for(int c=0;c<3;c++)if((mask&(4>>c))!=0){
                        int start=c;
                        while(c<2 && (mask&(2>>c))!=0)c++;
                        Rect(left+start*unit,top-r*unit,(c-start+.91)*unit,unit*.91,color);
                    }
                }
                left+=4*unit;
                if(left+3*unit>.57)break;
            }
        }
        var mode=state?.Fault==true?"CHECK SYSTEM":moving?"TRANSFERRING":state?.Running==true?"MONITORING":"IDLE";
        Text(mode,.323,signal,.010);
        Text(state==null?"CONNECTING":$"{state.Fill*100:0}% FULL",.323,capacity,.010,true);
        // Split the gauge into disjoint intervals. No overlaid, coplanar triangles.
        double fill=1.13*(double)Math.Clamp(state?.Fill??0m,0m,1m);
        void Gauge(double left,double right,Ink ink){
            if(!moving){Rect(-.566+left,.246,right-left,.012,ink);return;}
            double marker=now%900/900d;
            double a=Math.Clamp(marker,left,right),b=Math.Clamp(marker+.10,left,right);
            Rect(-.566+left,.246,a-left,.012,ink);
            Rect(-.566+a,.246,b-a,.012,White);
            Rect(-.566+b,.246,right-b,.012,ink);
        }
        Gauge(0,fill,capacity);
        Gauge(fill,1.13,Dim);
        Text(state?.Fault==true?state.Detail:"LAST SCAN",.201,White);
        if(state?.Fault!=true)Text(state?.LastScan??"--:--:--",.201,White,.009,true);
        Text(low>0?"LOW STOCK  "+low:"STOCK",.129,low>0?levels[0].Color:White);
        if(levels.Length==0)Text(state==null?"CHECKING STOCK":"NO TARGETS SET",.064,White);
        for(int row=0;row<Math.Min(2,levels.Length);row++){
            var level=levels[(row+(levels.Length>2?(int)(now/4000%levels.Length):0))%levels.Length];
            string counts=level.Counts;
            double unit=Math.Min(.009,.58/(counts.Length*4));
            int width=(int)((1.10-counts.Length*4*unit)/.036);
            Text(level.Name[..Math.Min(width,level.Name.Length)],.064-row*.063,White);
            Text(counts,.064-row*.063,level.Color,unit,true);
        }
        string[] tasks=state?.Tasks??[];
        Text("TASKS  "+tasks.Length,-.075,White);
        if(tasks.Length==0)Text("NO OPEN TASKS",-.14,White);
        for(int row=0;row<Math.Min(3,tasks.Length);row++)
            Text(tasks[(row+(tasks.Length>3?(int)(now/4000%tasks.Length):0))%tasks.Length],-.14-row*.065,White);
    }
}
