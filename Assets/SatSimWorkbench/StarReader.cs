using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace SatSimWorkbench
{
    // Layout shared with bright_stars.py and the structured buffer in SkyAtlas.shader.
    public struct SkyStar {
        public Vector3 direction;
        public float magnitude,bv;
    }

    public sealed class StarReader : IDisposable
    {
        readonly Locations paths;
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        Process worker;
        readonly string script;
        public volatile int percent;
        public readonly Task<SkyStar[]> Bright;

        public StarReader(Locations resolved){
            paths=resolved;
            script=Path.Combine(Form.AssetsPath,"bright_stars.py");
            Bright=Task.Factory.StartNew(ReadBright,stop.Token,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }

        SkyStar[] ReadBright(){
            string filename=null;
            // Python computes the cache fingerprint from the index and zone file metadata.
            var info=new ProcessStartInfo(paths.python,"-I -B -X utf8 \""+script+"\" \""+paths.catalog+"\" \""+paths.cache+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                StandardOutputEncoding=System.Text.Encoding.UTF8
            };
            using(var p=new Process{StartInfo=info}){
                lock(stop){
                    stop.Token.ThrowIfCancellationRequested();
                    p.Start();worker=p;
                }
                try{
                    string line;
                    while((line=p.StandardOutput.ReadLine())!=null){
                        if(int.TryParse(line,out int n))percent=n;
                        else filename=line;
                    }
                    p.WaitForExit();
                    if(p.ExitCode!=0 || !File.Exists(filename))
                        throw new IOException("亮星索引生成失败，请检查 Python、星表与缓存目录。");
                }finally{lock(stop)worker=null;}
            }
            var data=File.ReadAllBytes(filename);
            if(data.Length==0 || data.Length%20!=0)throw new IOException("亮星缓存损坏，请清除 bright-v1 缓存。");
            var result=new SkyStar[data.Length/20];
            var handle=System.Runtime.InteropServices.GCHandle.Alloc(result,System.Runtime.InteropServices.GCHandleType.Pinned);
            try{System.Runtime.InteropServices.Marshal.Copy(data,0,handle.AddrOfPinnedObject(),data.Length);}
            finally{handle.Free();}
            return result;
        }

        // Query a conservative cone of faint stars from native SSTRC7 zones.
        // Decode only when the view is steady. Bright stars stay on the GPU throughout.
        static readonly int[] bands={14,24,30,22,20};
        public SkyStar[] Faint(double ra,double dec,double radius,float limit,CancellationToken cancel){
            string dir=paths.catalog;
            var index=File.ReadAllBytes(Path.Combine(dir,"sstrc.acc"));
            if(index.Length!=864000)throw new IOException("星表索引长度不正确");
            const double rad=Math.PI/180;
            double width=Math.Abs(dec)+radius>=90?180:Math.Asin(Math.Sin(radius*rad)/Math.Cos(dec*rad))/rad;
            double cos=Math.Cos(radius*rad),cd=Math.Cos(dec*rad),sd=Math.Sin(dec*rad);
            var list=new List<SkyStar>();
            byte[] bytes=new byte[0];
            for(int i=Math.Max(0,(int)((90+dec-radius)*10)-1);i<=Math.Min(1799,(int)((90+dec+radius)*10)+1);i++){
                cancel.ThrowIfCancellationRequested();
                using(var file=File.OpenRead(Path.Combine(dir,"s"+i.ToString("D4")+".cat"))){
                    for(int j=0;j<60;j++){
                        double delta=Math.Abs(6*j+3-ra);
                        if(Math.Min(delta,360-delta)>width+3)continue;
                        int offset=(i*60+j)*8;
                        long pos=60L*BitConverter.ToUInt32(index,offset);
                        int length=checked(60*(int)BitConverter.ToUInt32(index,offset+4));
                        if(length==0)continue;
                        if(pos+length>file.Length)throw new IOException("星表分区长度不足");
                        if(bytes.Length<length)bytes=new byte[length];
                        file.Position=pos;
                        for(int n=0;n<length;){
                            int count=file.Read(bytes,n,length-n);
                            if(count==0)throw new EndOfStreamException();
                            n+=count;
                        }
                        for(int k=0;k<length;k+=60){
                            int mag=32000;
                            foreach(int b in bands){mag=BitConverter.ToInt16(bytes,k+b);if(mag<32000)break;}
                            if(mag<=10500 || mag>limit*1000)continue;
                            double a=BitConverter.ToInt32(bytes,k)*rad/3600000;
                            double d=BitConverter.ToInt32(bytes,k+4)*rad/3600000;
                            double c=Math.Cos(d),s=Math.Sin(d);
                            if(sd*s+cd*c*Math.Cos(a-ra*rad)<cos)continue;
                            int blue=BitConverter.ToInt16(bytes,k+20),v=BitConverter.ToInt16(bytes,k+22);
                            list.Add(new SkyStar{
                                direction=new Vector3((float)(Math.Cos(a)*c),(float)(Math.Sin(a)*c),(float)s),
                                magnitude=mag*.001f,bv=blue<32000&&v<32000?(blue-v)*.001f:.45f
                            });
                        }
                    }
                }
            }
            return list.ToArray();
        }

        public void Dispose(){
            lock(stop){
                stop.Cancel();
                if(worker!=null && !worker.HasExited)try{worker.Kill();}catch(InvalidOperationException){}
            }
        }
    }
}
