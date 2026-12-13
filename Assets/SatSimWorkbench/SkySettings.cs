using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace SatSimWorkbench
{
    public sealed partial class WorkbenchView
    {
        [Serializable] class SkyPreferences {
            public float light=1,radius=1,bloom=1,saturation=1,glow=1,offset=0;
            public bool galaxy=true,stars=true,frame=true;
            public void Bind(Atlas a){
                a.light=light;a.radius=radius;a.bloom=bloom;a.saturation=saturation;
                a.glow=glow;a.offset=offset;a.stars=stars;a.galaxy=galaxy;a.frame=frame;a.dirty=true;
            }
        }
        SkyPreferences preferences=new SkyPreferences();
        bool hideRail;
        Slider spanSlider;
        Label spanLabel;

        void SettingsRail(Atlas a,VisualElement top){
            var rail=Box(extra,"panel skyRail");
            Visible(rail,!hideRail);
            Button show=null;
            show=Btn(top,hideRail?"显示参数":"收起参数",()=>{
                hideRail=!hideRail;Visible(rail,!hideRail);
                show.text=hideRail?"显示参数":"收起参数";
            },"small");
            var heading=Box(rail,"row tools");
            Text(heading,"显示参数","section grow");
            var reset=new List<Action>();
            Btn(heading,"重置",()=>{foreach(var restore in reset)restore();},"small plain");
            var list=Add(rail,new ScrollView(ScrollViewMode.Vertical),"grow");
            var body=Box(list,"skyAdjust");
            var p=preferences;
            p.Bind(a);
            void Adjust(string label,float low,float high,float value,float initial,Action<float> change,bool angle=false){
                var row=Box(body,"row");
                Text(row,label,"grow");
                var val=Text(row,"","muted");
                var slider=Add(body,new Slider(low,high){value=value,name=label},"skySlider");
                string Number(float n)=>angle?Mathf.Pow(10,n).ToString("F2")+"°":n.ToString("F2");
                val.text=Number(value);
                slider.RegisterValueChangedCallback(e=>{
                    val.text=Number(e.newValue);change(e.newValue);
                    p.Bind(a);
                });
                if(angle){spanSlider=slider;spanLabel=val;}
                else reset.Add(()=>slider.value=initial);
            }
            void Layer(VisualElement row,string label,bool on,Action<bool> set){
                Button b=null;
                void State(bool flag){b.EnableInClassList("chosen",flag);set(flag);p.Bind(a);}
                b=Btn(row,label,()=>State(!b.ClassListContains("chosen")),"small nav");
                b.EnableInClassList("chosen",on);
                reset.Add(()=>State(true));
            }
            var layers=Box(body,"row skyLayers");
            Layer(layers,"银河",p.galaxy,x=>p.galaxy=x);
            Layer(layers,"星点",p.stars,x=>p.stars=x);
            Layer(layers,"视场框",p.frame,x=>p.frame=x);
            Adjust("垂直视角",Mathf.Log10(.12f),Mathf.Log10(105),Mathf.Log10(a.span),0,
                x=>a.Move(a.ra,a.dec,Mathf.Pow(10,x)),true);
            Adjust("银河亮度",0,2.5f,p.glow,1,x=>p.glow=x);
            Adjust("星点亮度",.1f,3,p.light,1,x=>p.light=x);
            Adjust("星点大小",.4f,2.5f,p.radius,1,x=>p.radius=x);
            Adjust("光晕强度",0,3,p.bloom,1,x=>p.bloom=x);
            Adjust("星色饱和度",0,1.6f,p.saturation,1,x=>p.saturation=x);
            Adjust("极限星等偏移",-3,1.5f,p.offset,0,x=>{p.offset=x;a.offset=x;a.Move(a.ra,a.dec,a.span);});
            Text(body,"正值显示更多暗星。仅影响预览。","hint skyNote");
            var footer=Box(rail,"row chapterFoot");
            applySky=Btn(footer,"设为赤经赤纬",()=>{
                if(Busy)return;
                form["trackMode"]="radec";
                form["ra"]=a.ra.ToString("F6",Invariant);
                form["dec"]=a.dec.ToString("F6",Invariant);
                Area(0);SelectPage(2);Status("已将星场中心设为固定赤经赤纬，曝光参数保持不变。");
            },"primary grow");
        }
    }
}
