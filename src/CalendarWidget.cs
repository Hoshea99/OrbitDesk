using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace OrbitDesk
{
    // Uses the existing planner as its only task / reminder store. A completed
    // recurring task is advanced by the planner in exactly the same way as usual.
    internal sealed class CalendarWidget : PlannerWidget
    {
        sealed class Entry {
            internal string Id,Title,Time;
            internal bool Done,Reminder;
            internal int Priority;
            internal DateTime Due;
            internal bool Late { get {return !Done&&(Time.Length==0?Due.Date<DateTime.Today:Due<DateTime.Now);} }
        }
        readonly Color Sun=Color.FromArgb(246,190,106), Late=Color.FromArgb(255,138,136);
        readonly Color Dim=Color.FromArgb(95,106,125);
        readonly Dictionary<DateTime,List<Entry>> days=new Dictionary<DateTime,List<Entry>>();
        static readonly List<Entry> Empty=new List<Entry>();
        static readonly string[] Week={"一","二","三","四","五","六","日"};
        readonly Timer timer;
        DateTime today=DateTime.Today, selected=DateTime.Today,firstClick=DateTime.MinValue;
        int scroll;
        internal CalendarWidget(Action<string,object> send,Action<string> open) : base(send,open){
            AccessibleName="桌面日历";
            timer=new Timer {Interval=30000};
            timer.Tick+=delegate {
                if(today!=DateTime.Today){
                    if(selected==today)Choose(DateTime.Today);
                    today=DateTime.Today;
                }
                if(Visible)Invalidate();
            };
            timer.Start();
        }
        protected override void Dispose(bool disposing){
            if(disposing&&timer!=null)timer.Dispose();
            base.Dispose(disposing);
        }
        internal void SetData(Dictionary<string,object> snapshot){
            days.Clear();
            foreach(var item in Items(snapshot,"tasks")){
                string raw=Value(item,"due");
                DateTime due;
                if(raw.Length<10 || !DateTime.TryParseExact(raw.Substring(0,Math.Min(raw.Length,16)),
                    new[]{"yyyy-MM-dd","yyyy-MM-dd'T'HH:mm"},CultureInfo.InvariantCulture,DateTimeStyles.None,out due))continue;
                List<Entry> rows;
                if(!days.TryGetValue(due.Date,out rows))days[due.Date]=rows=new List<Entry>();
                rows.Add(new Entry { Id=Value(item,"id"), Title=Value(item,"title"),Due=due,
                    Time=raw.Length>=16?raw.Substring(11,5):"", Done=IsTrue(item,"done"),
                    Reminder=IsTrue(item,"remind"), Priority=(int)Number(item,"priority") });
            }
            foreach(var rows in days.Values)rows.Sort((a,b)=>{
                int r=a.Done.CompareTo(b.Done);
                if(r==0)r=a.Due.CompareTo(b.Due);
                return r==0?b.Priority.CompareTo(a.Priority):r;
            });
            ClampScroll();
            Invalidate();
        }
        List<Entry> At(DateTime day){
            List<Entry> found;
            return days.TryGetValue(day,out found)?found:Empty;
        }
        DateTime FirstCell {
            get{
                var first=new DateTime(selected.Year,selected.Month,1);
                return first.AddDays(-(((int)first.DayOfWeek+6)%7));
            }
        }
        int CellHeight { get{return Math.Max(D(24),Math.Min(D(34),(Height-D(150))/6));} }
        int CellWidth {get{return Math.Max(1,(Width-D(12))/7);} }
        int LeftEdge {get{return (Width-CellWidth*7)/2;} }
        int GridTop {get{return D(61);} }
        int GridEnd {get{return GridTop+CellHeight*6;} }
        int ListTop {get{return GridEnd+D(39);} }
        int RowHeight { get{return D(29);} }
        int Rows { get{return Math.Max(1,(Height-ListTop)/RowHeight);} }
        int LastScroll {get{return Math.Max(0,At(selected).Count-Rows);} }
        Rectangle Today {get{return new Rectangle(Width-D(124),D(7),D(49),D(26));}}
        Rectangle Prev {get{return new Rectangle(Width-D(70),D(7),D(28),D(26));}}
        Rectangle Next {get{return new Rectangle(Width-D(39),D(7),D(28),D(26));}}
        Rectangle Add {get{return new Rectangle(Width-D(79),GridEnd+D(8),D(68),D(26));}}
        Rectangle Earlier {get{return new Rectangle(Width-D(139),GridEnd+D(8),D(25),D(26));}}
        Rectangle Later {get{return new Rectangle(Width-D(112),GridEnd+D(8),D(25),D(26));}}
        DateTime DayAt(Point p){
            if(p.X<LeftEdge || p.X>=LeftEdge+CellWidth*7 || p.Y<GridTop || p.Y>=GridEnd)return DateTime.MinValue;
            return FirstCell.AddDays((p.Y-GridTop)/CellHeight*7+(p.X-LeftEdge)/CellWidth);
        }
        Entry RowAt(Point p){
            if(p.Y<ListTop || p.Y>=ListTop+Rows*RowHeight)return null;
            int index=(p.Y-ListTop)/RowHeight+scroll;
            var rows=At(selected);
            return index<rows.Count?rows[index]:null;
        }
        void Choose(DateTime date){
            if(date.Year<1900||date.Year>9998)return;
            selected=date.Date;scroll=0;Invalidate();
        }
        void CreateTask(){Send("newDatedTask",selected.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));}
        void ClampScroll(){scroll=Math.Min(LastScroll,Math.Max(0,scroll));}
        void ScrollBy(int count){scroll+=count;ClampScroll();Invalidate();}
        protected override void OnResize(EventArgs e){
            base.OnResize(e);
            if(timer!=null)ClampScroll();
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            var p=e.Location;
            var date=DayAt(p);
            var item=RowAt(p);
            if(date!=DateTime.MinValue){
                var rows=At(date);
                Hover(date.ToString("M 月 d 日",CultureInfo.InvariantCulture)+" · "+rows.Count(t=>!t.Done)+" 项待办\n双击添加待办");
            }else if(item!=null)Hover(p.X<D(37)?(item.Done?"标为未完成":"标为完成"):
                (item.Time!=""?item.Time+(item.Reminder?" 到时提醒":"")+" · ":"")+item.Title+"\n点击编辑");
            else Hover(Today.Contains(p)?"回到今天":Prev.Contains(p)?"上个月":Next.Contains(p)?"下个月":
                Add.Contains(p)?"新建当日待办，可设置提醒":scroll>0&&Earlier.Contains(p)?"上一条":
                scroll<LastScroll&&Later.Contains(p)?"下一条":"");
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            var p=e.Location;
            if(e.Clicks==2 && firstClick==selected){CreateTask();firstClick=DateTime.MinValue;return;}
            firstClick=DateTime.MinValue;
            var date=DayAt(p);
            if(date!=DateTime.MinValue){Choose(date);firstClick=date;return;}
            if(Today.Contains(p)){Choose(DateTime.Today);return;}
            if(Prev.Contains(p)||Next.Contains(p)){Choose(selected.AddMonths(Prev.Contains(p)?-1:1));return;}
            if(Add.Contains(p)){CreateTask();return;}
            if(Earlier.Contains(p)){ScrollBy(-1);return;}
            if(Later.Contains(p)){ScrollBy(1);return;}
            var item=RowAt(p);
            if(item!=null)Send(p.X<D(37)?"toggleTask":"editTask",item.Id);
        }
        protected override void OnMouseWheel(MouseEventArgs e){
            base.OnMouseWheel(e);
            int step=e.Delta>0?-1:1;
            if(e.Y<GridEnd)Choose(selected.AddMonths(step));else ScrollBy(step);
        }
        void Arrow(Graphics g,Rectangle r,bool vertical,int direction,bool enabled){
            if(enabled&&r.Contains(Pointer))Box(g,r,6,Surface,Color.Empty);
            using(var pen=new Pen(enabled?Ink:Stroke,Math.Max(1.5f,D(1.5f)))){
                pen.StartCap=pen.EndCap=LineCap.Round;
                int x=r.X+r.Width/2,y=r.Y+r.Height/2,m=D(4),offset=direction*D(2);
                if(vertical)g.DrawLines(pen,new[]{new Point(x-m,y-offset),new Point(x,y+offset),new Point(x+m,y-offset)});
                else g.DrawLines(pen,new[]{new Point(x-offset,y-m),new Point(x+offset,y),new Point(x-offset,y+m)});
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(Width<D(200)||Height<D(190))return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            LabelText(g,new Rectangle(D(14),0,Width-D(140),D(39)),selected.ToString("yyyy 年 M 月",CultureInfo.InvariantCulture),Bold,Ink,false);
            Chip(g,Today,"今天",selected==today,true);
            Arrow(g,Prev,false,-1,true);Arrow(g,Next,false,1,true);
            for(int col=0;col<7;col++)
                LabelText(g,new Rectangle(LeftEdge+col*CellWidth,D(37),CellWidth,GridTop-D(37)),Week[col],Small,col>=5?Sun:Muted,true);
            DateTime start=FirstCell;
            for(int i=0;i<42;i++){
                var date=start.AddDays(i);
                var r=new Rectangle(LeftEdge+(i%7)*CellWidth,GridTop+(i/7)*CellHeight,CellWidth,CellHeight);
                bool current=date.Month==selected.Month,active=date==selected;
                int side=Math.Min(r.Width-D(3),D(40));
                var cell=new Rectangle(r.Left+(r.Width-side)/2,r.Top,side,r.Height-1);
                if(active||date==today||r.Contains(Pointer))
                    Box(g,cell,7,active?Sun:Surface,date==today&&!active?Sun:Color.Empty);
                var ink=active?BackColor:date==today?Sun:!current?Dim:i%7>=5?Color.FromArgb(230,201,158):Ink;
                LabelText(g,new Rectangle(r.Left,r.Top-D(2),r.Width,r.Height),date.Day.ToString(),active||date==today?Bold:MainText,ink,true);
                var entries=At(date);
                if(entries.Count==0)continue;
                int count=Math.Min(3,entries.Count(t=>!t.Done));
                int d=Math.Max(3,D(3)),cx=r.X+r.Width/2,cy=r.Bottom-D(6);
                var color=active?BackColor:count==0?Dim:entries.Any(t=>t.Late)?Late:Accent;
                using(var b=new SolidBrush(color)){
                    count=Math.Max(1,count);
                    for(int j=0;j<count;j++)g.FillEllipse(b,cx+(j*2+1-count)*d-d/2,cy,d,d);
                }
            }
            using(var p=new Pen(Stroke))g.DrawLine(p,D(11),GridEnd+D(4),Width-D(11),GridEnd+D(4));
            var list=At(selected);
            string header=selected.ToString("M 月 d 日",CultureInfo.InvariantCulture)+"  ·  "+list.Count(t=>!t.Done)+" 待办";
            LabelText(g,new Rectangle(D(13),Add.Y,Width-(LastScroll>0?D(153):D(95)),Add.Height),header,Bold,Ink,false);
            if(LastScroll>0){Arrow(g,Earlier,true,-1,scroll>0);Arrow(g,Later,true,1,scroll<LastScroll);}
            Chip(g,Add,"＋ 添加",true,true);
            if(list.Count==0){
                LabelText(g,new Rectangle(0,ListTop,Width,Math.Min(Height-ListTop,D(62))),"当天暂无安排",Small,Muted,true);return;
            }
            for(int i=0;i<Rows && i+scroll<list.Count;i++){
                var item=list[i+scroll];
                Rectangle row=new Rectangle(D(7),ListTop+i*RowHeight,Width-D(14),RowHeight-1);
                if(row.Contains(Pointer))Box(g,row,6,Surface,Color.Empty);
                int cy=row.Y+row.Height/2,cx=D(22),r=D(7);
                var tint=item.Done?Accent:item.Late?Late:item.Priority>=2?Sun:Muted;
                using(var p=new Pen(tint,Math.Max(1.5f,D(1.4f)))){
                    g.DrawEllipse(p,cx-r,cy-r,r*2,r*2);
                    if(item.Done)g.DrawLines(p,new[]{new Point(cx-D(3),cy),new Point(cx-D(1),cy+D(2)),new Point(cx+D(3),cy-D(2))});
                }
                string time=item.Time==""?"全天":item.Time;
                if(item.Reminder&&!item.Done)time+=" 提醒";
                int right=Width-D(item.Reminder&&!item.Done?96:59);
                LabelText(g,new Rectangle(D(37),row.Y,right-D(40),row.Height),item.Title,MainText,item.Done?Muted:Ink,false);
                LabelText(g,new Rectangle(right,row.Y,Width-right-D(10),row.Height),time,Small,item.Late?Late:item.Done?Dim:item.Reminder?Sun:Muted,true);
            }
        }
    }
}
