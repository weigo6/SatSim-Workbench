using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace SatSimWorkbench
{
    public sealed partial class WorkbenchView
    {
        int chapter;
        string search="";
        void BuildGuide(){
            string markdown=File.ReadAllText(Path.Combine(Form.AssetsPath,"Guide.md")).Replace("\r","");
            var chapters=markdown.Split(new[]{"\n## "},StringSplitOptions.None).Skip(1).ToArray();
            var names=chapters.Select(s=>s.Split('\n')[0].Trim()).ToArray();
            var jump=new[]{0,-1,0,1,2,3,4,5,6,0,6,-2,6};
            var rail=Box(extra,"panel guideRail");
            Text(rail,"使用教程","h1");
            var find=Add(rail,Edit("search",search),"search");
            find.textEdition.placeholder="搜索标题和正文";
            var list=Add(rail,new ScrollView(ScrollViewMode.Vertical),"grow");
            var paper=Box(extra,"panel grow");
            var read=Add(paper,new ScrollView(ScrollViewMode.Vertical),"grow");
            var article=Box(read,"article");
            var bottom=Box(paper,"row chapterFoot");
            void Index(){
                list.Clear();
                for(int i=0;i<chapters.Length;i++){
                    if(chapters[i].IndexOf(search.Trim(),StringComparison.OrdinalIgnoreCase)<0)continue;
                    int n=i;
                    var b=Btn(list,(i+1).ToString("00")+"     "+names[i],()=>Display(n),"chapter");
                    b.EnableInClassList("chosen",i==chapter);
                }
                if(list.contentContainer.childCount==0)Text(list,"未找到相关章节","hint");
            }
            void Display(int i){
                chapter=i;Index();article.Clear();bottom.Clear();
                Text(article,names[i],"h1");
                foreach(var raw in chapters[i].Split('\n').Skip(1)){
                    string s=raw.Trim();
                    if(s.Length==0)continue;
                    bool heading=s.StartsWith("### ");
                    Text(article,heading?s.Substring(4):s.Replace("`",""),heading?"subhead":"paragraph");
                }
                read.scrollOffset=Vector2.zero;
                Btn(bottom,"上一章",()=>Display(i-1),"plain").SetEnabled(i>0);
                Text(bottom,(i+1)+"  /  "+names.Length,"muted count");
                Btn(bottom,"下一章",()=>Display(i+1),"plain").SetEnabled(i+1<names.Length);
                Box(bottom,"grow");
                int target=jump[i];
                var go=Btn(bottom,"前往"+(target==-2?"视觉预览":target<0?"路径设置":sections[target]),()=>{
                    if(target<0)Area(target==-2?3:1);
                    else{Area(0);SelectPage(target);}
                },"outline");
                go.SetEnabled(!Busy);
            }
            find.RegisterValueChangedCallback(e=>{search=e.newValue;Index();});
            Display(chapter);
        }
    }
}
