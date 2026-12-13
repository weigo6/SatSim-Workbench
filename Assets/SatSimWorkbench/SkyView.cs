using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SatSimWorkbench
{
    public sealed partial class WorkbenchView
    {
        internal Atlas atlas;
        Image skyImage;
        Label skyStatus,skyCenter;
        Button applySky;
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        static float Scalar(string text,float fallback){
            string first=(text??"").Trim().TrimStart('[').TrimEnd(']').Split(',')[0];
            return float.TryParse(first,NumberStyles.Float,Invariant,out var x) && !float.IsNaN(x)&& !float.IsInfinity(x)?x:fallback;
        }
        [Serializable] class NativeView {public float x_fov,y_fov;public NativeFov fpa;}
        [Serializable] class NativeFov {public float x_fov,y_fov;}
        void BuildSky(){
            var sky=Box(extra,"panel grow atlasPanel");
            var top=Box(sky,"row tools");
            Text(top,"视觉预览","section");
            Text(top,"J2000","badge");
            skyStatus=Text(top,"","muted grow skyStatus");
            try{atlas=new Atlas(paths.Resolve());}
            catch(Exception e){Text(sky,"无法打开星场，请检查本机路径。"+e.Message,"paragraph");return;}
            var a=atlas;
            var w=Scalar(form["x_fov"],2);var h=Scalar(form["y_fov"],2);
            if(form["cameraMode"]=="json"){
                try{
                    var raw=JsonUtility.FromJson<NativeView>(form["cameraJson"]);
                    float x=raw.fpa?.x_fov??raw.x_fov,y=raw.fpa?.y_fov??raw.y_fov;
                    if(x>0)w=x;if(y>0)h=y;
                }catch(Exception){w=h=0;}
            }
            a.fov=new Vector2(Mathf.Max(0,w),Mathf.Max(0,h));
            a.roll=Scalar(form["roll"],0);
            void FormAim(){a.Move(Scalar(form["ra"],83.82f),Scalar(form["dec"],-5.39f),52);}
            void ResultAim(){var f=result.frames[index];a.Move((float)f.ra,(float)f.dec,30);}
            bool equatorial=form["trackMode"]=="radec";
            if(equatorial)FormAim();
            else if(result!=null)ResultAim();
            else a.Move(266.405f,-28.936f,56);

            Btn(top,"表单中心",FormAim,"small plain").SetEnabled(equatorial);
            Btn(top,"曝光中心",ResultAim,"small plain").SetEnabled(result!=null);
            Btn(top,"银心",()=>a.Move(266.405f,-28.936f,55),"small");
            Btn(top,"猎户座",()=>a.Move(83.82f,-5.39f,32),"small");
            Btn(top,"相机取景",()=>FitSky(),"small outline").SetEnabled(w>0&&h>0);

            var skyBox=Box(sky,"matt grow");
            skyImage=Add(skyBox,new Image{scaleMode=ScaleMode.StretchToFill},"image");
            var canvas=skyImage;
            canvas.name="starCanvas";
            canvas.style.position=Position.Absolute;
            Vector2 lastPoint=Vector2.zero;
            canvas.RegisterCallback<PointerDownEvent>(evt=>{
                if(evt.button!=0)return;
                lastPoint=evt.localPosition;
                if(evt.clickCount==2){
                    var p=a.Coords(lastPoint,canvas.contentRect.size);
                    a.Move(p.x,p.y,a.span);
                }
                canvas.CapturePointer(evt.pointerId);
                evt.StopPropagation();
            });
            void Pan(int pointer,Vector2 current){
                if(!canvas.HasPointerCapture(pointer) || (lastPoint-current).sqrMagnitude<.01f)return;
                var t=canvas.contentRect.center+lastPoint-current;
                var pos=a.Coords(t,canvas.contentRect.size);
                a.Move(pos.x,pos.y,a.span);
                lastPoint=current;
            }
            canvas.RegisterCallback<PointerMoveEvent>(evt=>Pan(evt.pointerId,evt.localPosition));
            canvas.RegisterCallback<PointerUpEvent>(evt=>{
                Pan(evt.pointerId,evt.localPosition);
                canvas.ReleasePointer(evt.pointerId);
            });
            canvas.RegisterCallback<WheelEvent>(evt=>{
                a.Move(a.ra,a.dec,a.span*Mathf.Pow(1.065f,Mathf.Clamp(evt.delta.y,-9,9)));
                evt.StopPropagation();
            });
            var bar=Box(sky,"row tools");
            skyCenter=Text(bar,"","grow key");
            Text(bar,"北上东左   /   拖动 · 滚轮缩放 · 双击居中","muted atlasHelp");
            Btn(bar,"−",()=>a.Move(a.ra,a.dec,a.span*1.4f),"small");
            Btn(bar,"＋",()=>a.Move(a.ra,a.dec,a.span/1.4f),"small");
            SettingsRail(a,top);
        }
        internal void FitSky(){
            var a=atlas;
            float angle=a.roll*Mathf.Deg2Rad;
            float c=Mathf.Abs(Mathf.Cos(angle)),s=Mathf.Abs(Mathf.Sin(angle));
            float ratio=skyImage.contentRect.width/Mathf.Max(1,skyImage.contentRect.height);
            float height=Mathf.Max((a.fov.x*c+a.fov.y*s)/ratio,a.fov.y*c+a.fov.x*s);
            a.Move(a.ra,a.dec,2*Mathf.Atan(.62f*height*Mathf.Deg2Rad)*Mathf.Rad2Deg);
        }
        void TickSky(){
            if(atlas==null)return;
            var a=atlas;var size=skyImage.parent.contentRect.size;
            float scale=Mathf.Clamp(Screen.width/1280f,1,2);
            a.Refresh(Mathf.RoundToInt(size.x*scale),Mathf.RoundToInt(size.y*scale));
            if(skyImage.image!=a.target)skyImage.image=a.target;
            skyStatus.text="   "+a.Status;
            skyCenter.text=$"RA   {a.ra:F4}°      Dec   {a.dec:F4}°      垂直视角   {a.span:F2}°";
            spanSlider.SetValueWithoutNotify(Mathf.Log10(a.span));
            spanLabel.text=a.span.ToString("F2")+"°";
            applySky.SetEnabled(!Busy);
        }
        void CloseSky(){
            if(atlas==null)return;
            skyImage.image=null;atlas.Dispose();atlas=null;
        }
    }
}
