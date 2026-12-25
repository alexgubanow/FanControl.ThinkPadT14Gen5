using System;
using System.Collections.Generic;
using ThinkPadT14Gen5;
int fails=0; void Check(string n,bool ok){Console.WriteLine((ok?"ok   ":"FAIL ")+n);if(!ok)fails++;}
SimEc Fresh(){var x=new SimEc();x.R[0x84]=0x87;x.R[0x85]=0x08;x.R[0x2F]=0x80;x.R[0x78]=50;return x;}
(SimEc,Governor,List<string>,bool[]) Rig(){var x=Fresh();var log=new List<string>();var alive=new[]{true};return(x,new Governor(new FanRegisters(new Ec(x)),()=>alive[0]?null:"watchdog not running",log.Add),log,alive);}

var e=Fresh();var f=new FanRegisters(new Ec(e));
Check("rpm 2183",f.TryReadRpm(out int r)&&r==2183);
e.R[0x84]=e.R[0x85]=0xFF;Check("0xFFFF rejected",!f.TryReadRpm(out r));
e.R[0x84]=0xFF;e.R[0x85]=0x0B;e.CarryAfter=e.Reads+2;Check("carry mid-read retried",f.TryReadRpm(out r)&&r==0x0C00);
var s=Fresh();s.Pending=true;Check("own leftover byte dropped once, then reads",new Ec(s).TryRead(0x84,out byte lo)&&lo==0x87);
Check("registers look right",new FanRegisters(new Ec(Fresh())).LooksRight(out _));
s=Fresh();s.R[0x78]=0xFF;Check("wrong registers refused",!new FanRegisters(new Ec(s)).LooksRight(out _));
{var ro=Fresh();var gg=new Governor(new FanRegisters(new Ec(ro)),()=>"read-only",_=>{});gg.Request(100);for(int i=0;i<5;i++)gg.Tick();gg.Reset();Check("read-only never writes",ro.Writes.Count==0&&!ro.Commands.Contains(0x81));}
Check("dead EC times out",!new Ec(new SimEc{Dead=true}).TryRead(0x84,out _));
e=Fresh();f=new FanRegisters(new Ec(e));bool any=false;
for(int v=0;v<256;v++)if(v!=0x80&&v!=0x40&&!(v>=1&&v<=7))any|=f.TrySetLevel((byte)v);
Check("only 1-7, 0x40, 0x80 writable",!any&&e.Writes.Count==0);

var(x1,g,log,alive)=Rig();
g.Tick();Check("idle never writes",x1.Writes.Count==0);
g.Request(0);g.Tick();Check("0 % is level 1, not off",x1.R[0x2F]==1);
g.Tick();g.Tick();Check("no rewrite when unchanged",x1.Writes.Count==1);
g.Request(50);g.Tick();Check("50 % is level 4",x1.R[0x2F]==4);
g.Request(58);g.Tick();Check("deadband holds level 4",x1.R[0x2F]==4);
g.Request(60);g.Tick();Check("60 % is level 5",x1.R[0x2F]==5);
g.Request(99);g.Tick();Check("99 % is level 7",x1.R[0x2F]==7);
g.Request(100);g.Tick();Check("100 % is full speed",x1.R[0x2F]==0x40);
g.Request(20);g.Tick();x1.R[0x2F]=0x80;g.Tick();Check("reapplied after firmware reset",x1.R[0x2F]==2);
x1.R[0x78]=92;g.Tick();Check("hot goes to auto",x1.R[0x2F]==0x80);
x1.R[0x78]=85;g.Tick();Check("stays auto at 85 C",x1.R[0x2F]==0x80);
x1.R[0x78]=82;g.Tick();Check("resumes at 82 C",x1.R[0x2F]==2);
x1.R[0x78]=0x80;g.Tick();g.Tick();Check("two bad temps tolerated",x1.R[0x2F]==2);g.Tick();Check("third bad temp goes to auto",x1.R[0x2F]==0x80);
x1.R[0x78]=50;g.Tick();alive[0]=false;g.Tick();Check("watchdog lost goes to auto",x1.R[0x2F]==0x80);alive[0]=true;
g.Tick();g.Suspended=true;g.Release();Check("sleep goes to auto",x1.R[0x2F]==0x80);g.Tick();Check("no control while asleep",x1.R[0x2F]==0x80);
g.Suspended=false;g.Tick();Check("resumes after sleep",x1.R[0x2F]==2);
Check("reset goes to auto",g.Reset()&&x1.R[0x2F]==0x80&&g.Wanted==null);
Check("only 0x2F ever written",x1.Writes.TrueForAll(w=>w.reg==0x2F));

(x1,g,log,alive)=Rig();x1.R[0x78]=0x80;g.Request(50);for(int i=0;i<5;i++)g.Tick();Check("no control without a temperature",x1.Writes.Count==0);
(x1,g,log,alive)=Rig();x1.IgnoreWrites=true;g.Request(50);for(int i=0;i<5;i++)g.Tick();int c=x1.Writes.Count;g.Tick();Check("gives up when writes do not stick",log.Exists(l=>l.Contains("giving up"))&&x1.Writes.Count==c);
(x1,g,log,alive)=Rig();x1.Clamp=5;g.Request(99);g.Tick();g.Tick();g.Tick();Check("clamped level accepted once",x1.R[0x2F]==5&&x1.Writes.Count==1);
(x1,g,log,alive)=Rig();g.Request(30);g.Tick();x1.Dead=true;for(int i=0;i<4;i++)g.Tick();x1.Dead=false;g.Tick();Check("control resumes after a short EC outage",x1.R[0x2F]==3);
x1.Dead=true;Check("failed release is reported",!g.Reset());x1.Dead=false;g.Tick();Check("failed release is retried",x1.R[0x2F]==0x80);
(x1,g,log,alive)=Rig();x1.StickOnce=0x90;g.Request(50);g.Tick();Check("0x90 not taken as a held level",x1.R[0x2F]==0x90);g.Tick();Check("retried after 0x90",x1.R[0x2F]==4);
Check("machine gate",Machine.IsSupported("LENOVO","21MMS42N00")&&!Machine.IsSupported("LENOVO","20XLS0911R")&&!Machine.IsSupported("LENOVO",null));
Console.WriteLine(fails+" failed");return fails;

class SimEc:IEcPorts{
 public byte[] R=new byte[256];public List<byte> Commands=new();public List<(byte reg,byte val)> Writes=new();
 public bool Pending,Dead,IgnoreWrites;public byte StickOnce;public int CarryAfter=-1,Reads,Clamp=255;
 byte o,cmd,reg;int stage,busy;
 public byte Read(ushort p){if(p==0x1604){if(Dead)return 2;if(busy>0){busy--;return 2;}return(byte)(Pending?1:0);}if(p!=0x1600)throw new Exception("port");Pending=false;return o;}
 public void Write(ushort p,byte v){if(busy>0||Pending||Dead)throw new Exception("protocol violation");busy=3;
  if(p==0x1604){Commands.Add(v);if(v!=0x80&&v!=0x81)throw new Exception("command");cmd=v;stage=1;return;}
  if(p!=0x1600||stage==0)throw new Exception("port");
  if(stage==1){reg=v;if(cmd==0x81){stage=2;return;}stage=0;o=R[v];Pending=true;if(++Reads==CarryAfter){R[0x84]=0;R[0x85]=0x0C;}return;}
  stage=0;Writes.Add((reg,v));if(StickOnce!=0){R[reg]=StickOnce;StickOnce=0;}else if(!IgnoreWrites)R[reg]=v<=7&&v>Clamp?(byte)Clamp:v;}
}
