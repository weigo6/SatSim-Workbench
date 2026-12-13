using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using Process=System.Diagnostics.Process;
using ProcessStartInfo=System.Diagnostics.ProcessStartInfo;

namespace SatSimWorkbench
{
    public sealed partial class WorkbenchView
    {
        readonly VisualElement main,footer,extra;
        readonly Button[] nav=new Button[4];
        Locations paths, draft;
        Label pathMessage;
        int area;
        static void Visible(VisualElement e,bool on)=>e.style.display=on?DisplayStyle.Flex:DisplayStyle.None;
        internal void Area(int selected){
            if(area==3)CloseSky();
            area=selected;
            for(int i=0;i<nav.Length;i++)nav[i].EnableInClassList("chosen",selected==i);
            Visible(main,selected==0);Visible(footer,selected==0);Visible(commands,selected==0);
            Visible(extra,selected!=0);
            extra.Clear();
            if(selected==1)BuildPaths();
            if(selected==2)BuildGuide();
            if(selected==3)BuildSky();
        }

        static TextField Edit(string key,string value,bool multi=false)
        {
            var f=new TextField{multiline=multi,value=value,name=key};
            if(multi)f.verticalScrollerVisibility=ScrollerVisibility.Auto;
            var selection=f.textSelection;
            selection.selectAllOnFocus=false;
            selection.selectAllOnMouseUp=false;
            selection.doubleClickSelectsWord=true;
            selection.tripleClickSelectsLine=true;
            f.RegisterCallback<FocusInEvent>(e=>f.AddToClassList("editing"));
            f.RegisterCallback<FocusOutEvent>(e=>f.RemoveFromClassList("editing"));
            return f;
        }
        void ExplainPath(string s,bool bad=false){
            if(pathMessage==null)return;
            pathMessage.text=s;
            pathMessage.EnableInClassList("error",bad);
        }
        void PathAction(Action action){
            try{action();}catch(Exception e){ExplainPath(e.Message,true);}
        }
        void BuildPaths(){
            var defaults=new Locations().Resolve();
            if(draft==null)draft=paths.Copy();
            var wrap=Box(extra,"panel pathPanel grow");
            var header=Box(wrap,"row pathHead");
            Text(header,"本机路径","h1 grow");
            Btn(header,"恢复默认值",()=>{draft=new Locations();Area(1);ExplainPath("已恢复默认值，保存后生效。");},"plain");
            Text(wrap,"留空使用默认值。相对路径以程序所在目录（编辑器中为项目根目录）为准。设置仅保存在本机。","hint intro");
            var list=Add(wrap,new ScrollView(ScrollViewMode.Vertical),"grow");
            var desc=new[]{"已安装 PyTorch 版 SatSim 的 python.exe","文件名须为 de421.bsp","包含 sstrc.acc 和 .cat 文件","视觉预览使用的赤道全景图","默认使用程序旁的 Runs","默认使用输出目录下的 .cache"};
            for(int i=0;i<Locations.Keys.Length;i++){
                string key=Locations.Keys[i], name=Locations.Names[i], ext=Locations.Types[i];
                var row=Box(list,"row location");
                var left=Box(row,"pathName");
                Text(left,name,"key");
                Text(left,desc[i],"muted");
                var f=Add(row,Edit(key,draft.Get(key)),"field grow");
                f.textEdition.placeholder="默认  ·  "+Path.GetFileName(defaults.Get(key));
                f.RegisterValueChangedCallback(e=>{draft.Set(key,e.newValue);ExplainPath("有未保存的修改。");});
                Btn(row,"浏览",()=>PathAction(()=>Picker.Browse(name,ext,string.IsNullOrWhiteSpace(f.value)?defaults.Get(key):f.value,value=>{
                    if(f.panel!=null)f.value=string.Equals(value,defaults.Get(key),StringComparison.OrdinalIgnoreCase)?"":value;
                },s=>ExplainPath(s,true))),"small");
                Btn(row,"定位",()=>PathAction(()=>{
                    string path=draft.Resolve().Get(key);
                    if(!File.Exists(path)&&!Directory.Exists(path))throw new IOException(name+" 尚不存在。");
                    Process.Start(new ProcessStartInfo("explorer.exe",(ext==""?"":"/select,")+"\""+path+"\""){UseShellExecute=false});
                }),"small plain");
                Btn(row,"复制",()=>PathAction(()=>{GUIUtility.systemCopyBuffer=draft.Resolve().Get(key);ExplainPath("已复制完整路径。");}),"small plain");
                Btn(row,"重置",()=>f.value="","small plain");
            }
            var bar=Box(wrap,"row pathFoot");
            pathMessage=Text(bar,"请使用可信的 Python 环境，校验配置时会加载 PyTorch 版 SatSim。","grow status");
            Btn(bar,"放弃修改",()=>{draft=paths.Copy();Area(1);},"plain");
            Btn(bar,"检查路径",()=>PathAction(()=>{
                var resolved=draft.Resolve();
                string error=resolved.Validate();
                if(error==""&&!File.Exists(resolved.galaxy)){ExplainPath("必需文件已找到。未设置可选的银河全景图。");return;}
                ExplainPath(error==""?"依赖文件已找到，保存时将创建所需目录。":"请检查 "+error,error!="");
            }));
            Btn(bar,"保存路径",()=>PathAction(()=>{
                draft.Save();paths=draft.Copy();last=null;
                ExplainPath("已保存，本机下一次提交将使用这些路径。");
                Status("本机路径已更新");
            }),"primary");
        }
    }
}
