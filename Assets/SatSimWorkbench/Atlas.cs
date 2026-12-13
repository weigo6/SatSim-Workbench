using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Object=UnityEngine.Object;

namespace SatSimWorkbench
{
    public sealed class Atlas : IDisposable
    {
        public float ra=83.82f,dec=-5.39f,span=52,light=1,glow=1,roll,radius=1,bloom=1,saturation=1,offset;
        public bool galaxy=true;
        public bool frame=true,stars=true;
        public Vector2 fov=new Vector2(2,2);
        public float Limit=>Mathf.Clamp(8.25f+4.6f*Mathf.Log10(50/span)+offset,3,19);
        public RenderTexture target;
        public bool dirty=true;
        StarReader reader;
        Material shader;
        Texture2D milky;
        ComputeBuffer near,all;
        Task<SkyStar[]> pending;
        CancellationTokenSource token;
        float settle;
        bool needDeep;
        string issue="",background="";
        public bool Ready=>all!=null && (Limit<=10.5f || (!needDeep && pending==null));
        public int Bright=>all?.count??0;
        public int Deep=>near?.count??0;
        public string Status=>issue!=""?issue:all==null?"准备 SSTRC7 亮星缓存   "+reader.percent+"%":
            background!=""?background:!Ready?"正在读取暗星…":!stars?"星点已关闭":"SSTRC7    /    极限星等 "+Limit.ToString("F1");

        public Atlas(Locations paths){
            var program=Resources.Load<Shader>("SatSimUI/SkyAtlas");
            if(!program || !program.isSupported)throw new InvalidOperationException("星场着色器不可用，需支持 Shader Model 4.5。");
            shader=new Material(program){hideFlags=HideFlags.HideAndDontSave};
            try{
                milky=new Texture2D(2,2,TextureFormat.RGB24,false,true);
                if(!milky.LoadImage(File.ReadAllBytes(paths.galaxy),true))throw new IOException();
                milky.wrapModeU=TextureWrapMode.Repeat;milky.wrapModeV=TextureWrapMode.Clamp;
                shader.SetTexture("_MilkyWay",milky);
            }catch(Exception){
                background="银河图未加载，请检查路径";
                shader.SetTexture("_MilkyWay",Texture2D.blackTexture);
            }
            reader=new StarReader(paths);
            Move(ra,dec,span);
        }

        public void Move(float a,float d,float height){
            ra=Mathf.Repeat(a,360);dec=Mathf.Clamp(d,-90,90);span=Mathf.Clamp(height,.12f,105);
            token?.Cancel();pending=null;
            settle=Time.realtimeSinceStartup+.18f;
            needDeep=Limit>10.5f;
            dirty=true;
        }
        public float Tangent=>Mathf.Tan(span*Mathf.Deg2Rad*.5f);
        public Vector2 Coords(Vector2 local,Vector2 size){
            Basis(out var center,out var right,out var up);
            var t=(local-size*.5f)*(2*Tangent/size.y);
            var ray=(center+right*t.x-up*t.y).normalized;
            return new Vector2(Mathf.Repeat(Mathf.Atan2(ray.y,ray.x)*Mathf.Rad2Deg,360),
                Mathf.Asin(Mathf.Clamp(ray.z,-1,1))*Mathf.Rad2Deg);
        }
        void Basis(out Vector3 center,out Vector3 right,out Vector3 up){
            float a=ra*Mathf.Deg2Rad,d=dec*Mathf.Deg2Rad;
            center=new Vector3(Mathf.Cos(d)*Mathf.Cos(a),Mathf.Cos(d)*Mathf.Sin(a),Mathf.Sin(d));
            right=new Vector3(Mathf.Sin(a),-Mathf.Cos(a),0);
            up=Vector3.Cross(right,center);
        }

        static ComputeBuffer Upload(SkyStar[] array){
            if(array.Length==0)return null;
            var buf=new ComputeBuffer(array.Length,20);
            buf.SetData(array);
            return buf;
        }
        public void Refresh(int w,int h){
            if(w<10 || h<10)return;
            if(target==null || Math.Abs(w-target.width)>1 || Math.Abs(h-target.height)>1){
                FreeTarget();
                target=new RenderTexture(w,h,0,RenderTextureFormat.ARGB32){name="Sky preview"};
                target.Create();Move(ra,dec,span);
            }
            w=target.width;h=target.height;
            if(all==null && issue=="" && reader.Bright.IsCompleted){
                try{all=Upload(reader.Bright.GetAwaiter().GetResult());}
                catch(Exception e){issue=e.Message;}
                dirty=true;
            }
            if(needDeep && Time.realtimeSinceStartup>settle){
                needDeep=false;
                float aspect=(float)w/h;
                float radius=Mathf.Atan(Tangent*Mathf.Sqrt(1+aspect*aspect))*Mathf.Rad2Deg;
                var a=ra;var d=dec;var limit=Limit;
                token=new CancellationTokenSource();
                var cancel=token.Token;
                pending=Task.Factory.StartNew(()=>reader.Faint(a,d,radius+.02f,limit,cancel),cancel,
                    TaskCreationOptions.LongRunning,TaskScheduler.Default);
            }
            if(pending!=null && pending.IsCompleted){
                near?.Release();near=null;
                try{near=Upload(pending.GetAwaiter().GetResult());}
                catch(Exception){issue="暗星读取失败，请检查星表分区。";}
                pending=null;dirty=true;
            }
            if(!dirty)return;
            dirty=false;
            Basis(out var aim,out var right,out var up);
            shader.SetVector("_Right",right);shader.SetVector("_Up",up);shader.SetVector("_Aim",aim);
            shader.SetVector("_View",new Vector4(Tangent*w/h,Tangent,w,h));
            float r=-roll*Mathf.Deg2Rad;
            shader.SetVector("_Frame",new Vector4(frame?fov.x*Mathf.Deg2Rad/2:0,fov.y*Mathf.Deg2Rad/2,Mathf.Cos(r),Mathf.Sin(r)));
            shader.SetFloat("_Limit",Limit);
            shader.SetFloat("_Intensity",light);
            shader.SetFloat("_Galaxy",galaxy?glow:0);
            shader.SetFloat("_Radius",radius);
            shader.SetFloat("_Bloom",bloom);
            shader.SetFloat("_Saturation",saturation);
            var old=RenderTexture.active;
            try{
                RenderTexture.active=target;
                GL.Clear(false,true,Color.black);
                shader.SetPass(0);
                Graphics.DrawProceduralNow(MeshTopology.Triangles,3,1);
                if(stars){Plot(all);if(Limit>10.5f)Plot(near);}
            }finally{RenderTexture.active=old;}
        }

        void Plot(ComputeBuffer data){
            if(data==null)return;
            shader.SetBuffer("_Catalog",data);
            shader.SetPass(1);
            Graphics.DrawProceduralNow(MeshTopology.Triangles,6,data.count);
        }
        void FreeTarget(){
            if(target!=null){target.Release();Object.DestroyImmediate(target);target=null;}
        }
        public void Dispose(){
            token?.Cancel();reader.Dispose();all?.Release();near?.Release();
            FreeTarget();
            Object.DestroyImmediate(shader);Object.DestroyImmediate(milky);
        }
    }
}
