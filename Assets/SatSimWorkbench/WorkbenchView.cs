using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using System.Diagnostics;
using Debug=UnityEngine.Debug;

namespace SatSimWorkbench
{
    public sealed partial class WorkbenchView : IDisposable
    {
        readonly VisualElement root, panel, tabs, page, commands;
        readonly ScrollView scroll;
        readonly Label message, title, badge, info, metrics, counter;
        readonly Button start, validate, switchImage, prev, next, folder, fit;
        readonly Image image;
        readonly Font font;
        Form form;
        int tab, index;
        Job job;
        string last, resultPath;
        bool enhanced, full;
        Result result;
        InputSummary inputs;
        Texture2D texture;
        float refresh;
        readonly string[] sections={"观测者","相机","姿态","目标","标定","天光","输出"};

        static T Add<T>(VisualElement parent,T element,string style) where T:VisualElement
        {
            foreach(var c in style.Split(' ')) if(c.Length>0) element.AddToClassList(c);
            parent.Add(element);
            return element;
        }
        static VisualElement Box(VisualElement p,string style) => Add(p,new VisualElement(),style);
        static Label Text(VisualElement p,string s,string style="") => Add(p,new Label(s){enableRichText=false},style);
        Button Btn(VisualElement p,string s,Action cb,string style="") =>
            Add(p,new Button(()=>Guard(cb)){text=s}, "btn "+style);
        void Guard(Action cb){try{cb();}catch(Exception ex){Status(ex.Message,true);}}
        void Status(string s,bool error=false)
        {
            if(error && area==1){ExplainPath(s,true);return;}
            message.text=s;
            message.tooltip=s;
            message.EnableInClassList("error",error);
        }
        public WorkbenchView(VisualElement host)
        {
            form=Form.Load();
            string warning=null;
            try{paths=Locations.Read();}catch(Exception){paths=new Locations();warning="无法读取本机路径，已回退到默认值。";}
            root=Box(host,"work");
            root.styleSheets.Add(Resources.Load<StyleSheet>("SatSimUI/Workbench"));
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},16);
            root.style.unityFontDefinition=FontDefinition.FromFont(font);
            root.style.unityFont=font;

            var header=Box(root,"row header");
            Add(Box(header,"symbol"),new Image{image=Resources.Load<Texture2D>("SatSimUI/SatSimIcon"),scaleMode=ScaleMode.ScaleToFit},"image");
            Text(header,"SatSim","brand");
            var navGroup=Box(header,"row navGroup");
            var names=new[]{"工作台","路径设置","使用教程","视觉预览"};
            foreach(int i in new[]{0,3,1,2}){
                int to=i;
                nav[i]=Btn(navGroup,names[i],()=>Area(to),"nav");
            }
            Box(header,"grow");

            commands=Box(header,"row");
            Btn(commands,"地基星场",()=>Preset(false),"plain");
            Btn(commands,"天基跟踪",()=>Preset(true),"plain");
            Btn(commands,"载入方案",Load);
            Btn(commands,"保存方案",Save,"outline");

            extra=Box(root,"row main");
            main=Box(root,"row main");
            panel=Box(main,"panel settings");
            tabs=Box(panel,"row tabs");
            for(int i=0;i<sections.Length;i++){
                int t=i;
                Btn(tabs,sections[i],()=>{tab=t;Redraw();},"tab grow");
            }
            scroll=Add(panel,new ScrollView(ScrollViewMode.Vertical),"grow scroll");
            scroll.horizontalScrollerVisibility=ScrollerVisibility.Hidden;
            page=Box(scroll,"page");

            var visual=Box(main,"panel viewer grow");
            var tools=Box(visual,"row tools");
            title=Text(tools,"曝光预览","section");
            badge=Text(tools,"示例","badge");
            Box(tools,"grow");
            prev=Btn(tools,"上一帧",()=>{index--;Show();},"small");
            counter=Text(tools,"1 / 1","count");
            next=Btn(tools,"下一帧",()=>{index++;Show();},"small");
            var matt=Box(visual,"matt grow");
            image=Add(matt,new Image{scaleMode=ScaleMode.ScaleToFit},"image");
            var actions=Box(visual,"row actions");
            info=Text(actions,"","muted grow");
            fit=Btn(actions,"中心 2×",()=>{full=!full;Scale();},"small");
            switchImage=Btn(actions,"原始 JPEG",()=>{enhanced=!enhanced;Show();},"small");
            metrics=Text(visual,"","metrics");

            footer=Box(root,"row footer");
            message=Text(footer,"就绪","grow status");
            folder=Btn(footer,"打开目录",Open);
            validate=Btn(footer,"校验并导出配置",()=>Submit(true));
            start=Btn(footer,"生成 FITS",()=>{if(job!=null)job.Cancel();else Submit(false);},"primary");
            root.RegisterCallback<GeometryChangedEvent>(e=>root.EnableInClassList("compact",e.newRect.width<1100));
            Redraw();
            Example();Area(0);
            if(warning!=null)Status(warning,true);
        }
        void Example()
        {
            image.image=Resources.Load<Texture2D>("SatSimUI/Example");
            prev.SetEnabled(false); next.SetEnabled(false);switchImage.SetEnabled(false);
            info.text="地基示例   /   512 × 512 px   /   增强 JPEG";
            metrics.text="RA  83.820°      Dec  −5.390°       曝光  1 s       恒星标注  974       目标  0";
        }
        void Scale()
        {
            image.style.width=full?Length.Percent(200):Length.Percent(100);
            image.style.height=full?Length.Percent(200):Length.Percent(100);
            fit.text=full?"适应":"中心 2×";
        }
        void Show()
        {
            var f=result.frames[index];
            var path=Path.Combine(resultPath,"exposure","AnnotatedImages",f.stem+(enhanced?"_enhanced":"")+".jpg");
            if(texture==null) texture=new Texture2D(2,2,TextureFormat.RGB24,false);
            if(!texture.LoadImage(File.ReadAllBytes(path))) throw new IOException("无法载入预览");
            image.image=texture; image.MarkDirtyRepaint();
            title.text="曝光预览";
            badge.text=enhanced?"增强":"原始";
            badge.tooltip=resultPath;
            info.text=f.utc.Replace("T"," ").Substring(0,19)+" UTC    /    "+f.width+" × "+f.height;
            counter.text=(index+1)+" / "+result.frames.Length;
            prev.SetEnabled(index>0);
            next.SetEnabled(index<result.frames.Length-1);
            switchImage.SetEnabled(result.enhanced);
            switchImage.text=enhanced?"原始 JPEG":"增强 JPEG";
            metrics.text=$"RA  {f.ra:F4}°     Dec  {f.dec:F4}°     峰值  {f.peak:F0} ADU     恒星标注  {f.stars}     目标标注  {f.targets}";
            if(f.skyElectrons>=0)metrics.text+=$"     背景均值  {f.skyElectrons:G5} e⁻/px";
        }
        void Preset(bool space)
        {
            var d=Form.Load();

            if(space){
                d["siteMode"]="twobody"; d["targetMode"]="twobody";
                d["trackMode"]="rate"; d["exposure"]="0.2"; d["boxes"]="true";
            }
            inputs=null;form=d; tab=0; Redraw();Status(space?"已载入天基二体跟踪示例":"已载入地基无目标示例");
        }
        void Save(){
            var path=Picker.Json(true);
            if(string.IsNullOrEmpty(path))return;
            form.Save(path);Status("方案已保存至 "+path);
        }
        void Load(){
            var path=Picker.Json();
            if(string.IsNullOrEmpty(path))return;
            LoadPlan(path);
        }
        internal void LoadPlan(string path){
            var data=Form.Load(path);

            inputs=null;form=data;tab=0;Redraw();Status("已载入 "+Path.GetFileName(path));
        }
        void Open(){
            string dir=last??paths.Resolve().output;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe","\""+dir+"\""){UseShellExecute=false});
        }
        public void Submit(bool check)
        {
            if(job!=null)return;
            var j=new Job();
            try{j.Start(form,paths.Resolve(),check);}catch{j.Dispose();throw;}
            job=j;last=job.Folder;
            nav[1].SetEnabled(false);panel.SetEnabled(false); commands.SetEnabled(false);validate.SetEnabled(false);
            start.text="取消任务";start.AddToClassList("stop");
            Status("正在提交");
        }
        public bool Busy=>job!=null;
        public string LastFolder=>last;
        public void Tick(){
            if(area==3)TickSky();
            if(job==null || Time.realtimeSinceStartup<refresh)return;
            refresh=Time.realtimeSinceStartup+0.25f;
            if(!job.Finished){Status(job.Progress());return;}
            try{
                job.Verify();
                if(job.Cancelled)Status("已取消 · 目录可能包含未完成的产品");
                else{
                    inputs=JsonUtility.FromJson<InputSummary>(File.ReadAllText(Path.Combine(last,"inputs.json")));
                    if(tab==4 || tab==5)Redraw(false);
                    if(job.Checking){
                        Status($"校验通过   /   {inputs.width} × {inputs.height}   /   {inputs.mapCount} 张输入图   /   静态背景均值 {inputs.staticMeanElectrons:G5} e⁻/px/帧");
                        return;
                    }
                    result=JsonUtility.FromJson<Result>(File.ReadAllText(Path.Combine(last,"result.json")));
                    resultPath=last;index=0;enhanced=result.enhanced;full=false;Scale();Show();
                    Status($"生成完成 · PyTorch {result.device}   /   {result.frames.Length} 帧   /   {result.seconds:F1} s   /   {Path.GetFileName(last)}");
                }
            }catch(Exception ex){Status(ex.Message,true);}
            finally{
                job.Dispose(); job=null;
                nav[1].SetEnabled(true);panel.SetEnabled(true);commands.SetEnabled(true);validate.SetEnabled(true);
                start.text="生成 FITS";start.RemoveFromClassList("stop");
            }
        }
        public void Dispose(){
            CloseSky();
            job?.Cancel();job?.Dispose();job=null;
            root.RemoveFromHierarchy();
            if(texture!=null)UnityEngine.Object.DestroyImmediate(texture);
            if(font!=null)UnityEngine.Object.DestroyImmediate(font);
        }
    }
}
