using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace SatSimWorkbench
{
    public sealed partial class WorkbenchView
    {
        void Heading(string s)=>Text(page,s,"heading");
        void Hint(string s)=>Text(page,s,"hint");
        void Input(string k,string label,bool large=false,bool import=false)
        {
            var line=Box(page,"row inputRow");
            Text(line,label,"fieldLabel"+(large?" grow":""));
            var f=Edit(k,form[k],large);
            f.RegisterValueChangedCallback(e=>form[k]=e.newValue.Trim());
            if(import)Btn(line,"导入 JSON",()=>{
                var path=Picker.Json();
                if(!string.IsNullOrEmpty(path)) f.value=File.ReadAllText(path);
            },"small");
            Add(large?page:line,f,large?"multi":"grow field");
        }
        void Toggle(string k,string label)
        {
            var b=Btn(page,"",()=>{},"toggle");
            void Update(){
                var on=form[k]=="true";
                b.text=(on?"  ●   ":"  ○   ")+label;
                b.EnableInClassList("on",on);
            }
            b.clicked+=()=>{form[k]=form[k]=="true"?"false":"true"; Update();};
            Update();
        }
        string Choice(string k,params string[] values)
        {
            var group=Box(page,"row choices");
            foreach(var item in values){
                var pair=item.Split('|');
                var b=Btn(group,pair[1],()=>{form[k]=pair[0];Redraw(false);},"option grow");
                b.EnableInClassList("active",form[k]==pair[0]);
            }
            return form[k];
        }
        void Orbit(string key,string mode)
        {
            if(mode=="tle"){
                Input(key+"Tle","TLE   /   分两行粘贴，不含名称",true);
                Btn(page,"从文件载入 TLE",()=>Picker.Browse("两行轨道根数","tle,txt","",path=>{
                    var lines=File.ReadAllLines(path).Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray();
                    if(lines.Length==3 && !lines[0].StartsWith("1 "))lines=lines.Skip(1).ToArray();
                    if(lines.Length!=2)throw new InvalidDataException("请选择只含一组 TLE 的文件");
                    page.Q<TextField>(key+"Tle").value=string.Join("\n",lines);
                },s=>Status(s,true)),"small");
            }else{
                Input(key+"Position","地心位置  ·  km");
                Input(key+"Velocity","速度  ·  km/s");
                Input(key+"Epoch","历元  ·  UTC");
                Hint("按 X, Y, Z 顺序输入三个分量。历元留空时使用曝光起始时间。");
            }
        }
        internal void SelectPage(int i){tab=i; Redraw();}
        void Redraw(bool reset=true)
        {
            for(int i=0;i<tabs.childCount;i++)tabs[i].EnableInClassList("active",i==tab);
            page.Clear();
            if(reset)scroll.scrollOffset=Vector2.zero;
            switch(tab){
                case 0: Observer();break;
                case 1: Camera();break;
                case 2: Attitude();break;
                case 3: Target();break;
                case 4: Calibration();break;
                case 5: Sky();break;
                case 6: Products();break;
            }
        }
        void Observer()
        {
            Heading("观测时刻");
            Input("utc","起始时间  ·  UTC");
            Hint("使用 ISO 8601 时间，Z 表示协调世界时。");
            Heading("观测平台");
            string mode=Choice("siteMode","ground|地基","twobody|天基 · 二体","tle|天基 · TLE","json|原生 JSON");
            if(mode=="ground"){
                Input("lat","纬度  ·  °");
                Input("lon","经度  ·  °");
                Input("alt","海拔  ·  km");
                Hint("北纬、东经为正。方位与仰角指向可在姿态页设置。");
            }else if(mode=="json"){
                Input("siteJson","geometry.site",true,true);
                Hint("可导入经纬高、TLE、位置速度或采样星历。track 和 gimbal 由姿态页设置，时间取本页 UTC。");
            }else Orbit("site",mode);
            Heading("数据来源");
            Text(page,"SSTRC7 恒星星表     ·     DE421 行星星历","data");
        }
        void Camera()
        {
            Heading("成像探测器");
            if(Choice("cameraMode","form|参数设置","json|原生 fpa")=="json"){
                Input("cameraJson","相机  /  fpa",true,true);
                Hint("接收 fpa 片段或完整配置中的 fpa，缺失项取默认相机值。曝光时长、间隔和帧数分别取 time.exposure、time.gap 和 num_frames。");
            }else{
                Input("width","宽度  ·  px");Input("height","高度  ·  px");
                Input("x_fov","水平视场  ·  °");Input("y_fov","垂直视场  ·  °");
                Hint("沿用 SatSim 的 TAN 平面跨度。像元尺度 = 视场 / 像素数。");
                Heading("曝光序列");
                Input("exposure","曝光时间  ·  s");Input("gap","帧间空档  ·  s");Input("frames","总帧数");
                Input("zeropoint","光度零点  ·  mag");
                Heading("光学点扩散函数");
                if(Choice("psf","gaussian|Gaussian","poppy|POPPY")=="gaussian")
                    Input("eod","单像元能量 EOD");
                else{
                    Input("apertureMm","入瞳直径  ·  mm");Input("obscurationRatio","中心遮挡直径比");Input("wavelengthNm","波长  ·  nm");
                    Hint("POPPY 要求横纵角像素尺度一致。");
                }
                Heading("噪声与数字化");
                Input("darkCurrent","暗电流  ·  e⁻/px/s");Input("readNoise","读出噪声  ·  e⁻");
                Input("fpaBias","像面偏置  ·  e⁻");Input("gain","增益  ·  e⁻/ADU");Input("a2dBias","数字偏置  ·  ADU");Input("fullWell","满阱容量  ·  e⁻");
            }
            Hint("逐像素响应图请在“标定”页选择。自然天光和杂散光在“天光”页设置。");
        }
        void Attitude()
        {
            Heading("相机指向");
            var m=Choice("trackMode","radec|赤经赤纬","fixed|方位仰角","rate|跟踪","sidereal|恒星时","rate-sidereal|混合","json|JSON");
            Input("roll","滚转  ·  °");
            if(m=="radec"){
                Input("ra","赤经 RA  ·  °");Input("dec","赤纬 Dec  ·  °");
                Hint("单值保持指向。用逗号分隔多个值，可在采集期间按 SatSim 规则插值。");
            }else if(m=="fixed"){
                Input("az","方位 Az  ·  °");Input("el","仰角 El  ·  °");
                Hint("仅适用于地基，可填单值或以逗号分隔起止角度。");
            }else if(m=="json"){
                Input("trackJson","geometry.site.track",true,true);
                Hint("可导入 track 或含 track 的 site。若含 gimbal.rotation 则覆盖上面的滚转值。");
            }else{
                Hint(m=="rate"?"rate 持续跟踪参考轨道。":m=="sidereal"?"sidereal 保持开始时的视线方向。":"rate-sidereal 在最后一帧切换到恒星时跟踪。");
                Heading("指向参考");
                var source=Choice("trackSource","target|首个成像目标","twobody|独立二体","tle|独立 TLE");
                if(source!="target")Orbit("track",source);
                else Hint("请在目标页设置 TLE 或二体目标。选择独立轨道时无需在图中加入目标。");
            }
            Heading("天文修正");
            Toggle("light","光行时");Toggle("aberration","恒星光行差");Toggle("deflect","引力偏折");
        }
        void Target()
        {
            Heading("成像目标");
            var m=Choice("targetMode","none|无目标","line|像面轨迹","twobody|二体","tle|TLE","json|JSON");
            if(m=="none"){
                Hint("只生成恒星与天空背景。若需跟踪轨道，请在姿态页选择独立参考。");
                return;
            }
            if(m=="json"){
                Input("targetJson","geometry.obs.list",true,true);
                Hint("接收单个目标、目标数组或 obs。支持 line、line-polar、tle、twobody、ephemeris、gc、observation。");
            }else{
                Input("targetName","名称");
                if(m=="line"){
                    Input("origin","起点  ·  行, 列");Input("speed","速度  ·  px/s");
                    Hint("起点为归一化行、列，0.5, 0.5 为中心。速度也按行、列填写。");
                }else Orbit("target",m);
                Heading("目标光度");
                if(m=="line" || Choice("brightness","mv|固定星等","sphere|朗伯球体")=="mv")Input("mv","视星等  ·  mag");
                else{Input("diameter","球体直径  ·  m");Input("albedo","反照率");}
            }
            if(m!="line") Toggle("shadow","计算地球阴影");
        }
        void Products()
        {
            Heading("计算设置");
            var m=Choice("render","epsf|ePSF","fftconv2p|FFT 卷积");
            Input("osf","空间过采样"); Input("temporal","时间过采样");
            Hint("时间采样填 auto 或正整数。");
            if(m=="epsf")Input("kernel","奇数核宽  ·  px");
            Input("padding","边缘填充  ·  px");Input("seed","随机种子");
            Heading("数据产品");
            Hint("始终保存 FITS、原始 JPEG、标注 JSON 与运行配置。");
            Toggle("truth","真值 TIFF");Toggle("stars","恒星标注");Input("threshold","恒星阈值  ·  mag");
            Toggle("segmentation","实例分割 TIFF");Hint("密集星场逐星分割耗时较长，可调低星等阈值。");
            Toggle("boxes","预览标记目标");Toggle("enhance","另存增强 JPEG");
        }
    }
}
