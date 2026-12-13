using System;
using System.IO;
using UnityEngine.UIElements;

namespace SatSimWorkbench
{
    public sealed partial class WorkbenchView
    {
        void MapInput(string key,string label,MapSummary summary)
        {
            var line=Box(page,"row inputRow");
            Text(line,label,"fieldLabel grow");
            var file=Edit(key,form[key]);
            Btn(line,"选择文件",()=>{
                string path=Picker.Map(form[key]);
                if(!string.IsNullOrEmpty(path)) file.value=path;
            },"small");
            Btn(line,"清空",()=>file.value="","small");
            Add(page,file,"mapPath");
            var detail=Text(page,"","hint");
            void Describe(){
                string value=form[key];
                bool known=summary!=null && string.Equals(summary.source,value,StringComparison.OrdinalIgnoreCase);
                detail.text=known?$"{Path.GetFileName(value)}     最小 {summary.minimum:G4}    均值 {summary.mean:G4}    最大 {summary.maximum:G4}":
                            string.IsNullOrEmpty(value)?"":Path.GetFileName(value);
                detail.style.display=string.IsNullOrEmpty(detail.text)?DisplayStyle.None:DisplayStyle.Flex;
                file.tooltip=value;
            }
            file.RegisterValueChangedCallback(e=>{form[key]=e.newValue.Trim().Trim('"');Describe();});
            Describe();
        }
        void Calibration()
        {
            Heading("探测器标定");
            var mode=Choice("calibration","off|沿用相机参数","on|使用逐像素标定");
            Hint("相对增益作用于入射光信号。暗电流按曝光时间累积，偏置在数字化前加入。");
            if(mode=="off"){
                Heading("当前响应");
                if(form["cameraMode"]=="json")Hint("读取原生 fpa 中的 gain、bias 和 dark_current。缺失项使用默认值。");
                else{
                    Text(page,"像面相对增益     1","data");
                    Text(page,"像面偏置            "+form["fpaBias"]+" e⁻/px","data");
                    Text(page,"暗电流                "+form["darkCurrent"]+" e⁻/px/s","data");
                }
                Hint("此处的相对增益不改变相机页的数字转换增益（e⁻/ADU）。");
                return;
            }
            string size=form["cameraMode"]=="json"?"原生 fpa 的高度 × 宽度":form["height"]+" 行 × "+form["width"]+" 列";
            Heading("二维标定图");
            Hint("选择至少一张 FITS 主图或 NPY 数组，尺寸为 "+size+"。留空的项沿用相机设置。");
            MapInput("gainMap","相对增益  ·  无量纲",inputs?.maps?.gainMap);
            MapInput("biasMap","像面偏置  ·  e⁻/px",inputs?.maps?.biasMap);
            MapInput("darkMap","暗电流  ·  e⁻/px/s",inputs?.maps?.darkMap);
            Hint("增益和暗电流不可为负。校验时保存副本并显示统计值，完整记录见 inputs.json。");
        }
        void Sky()
        {
            Heading("自然天光");
            var mode=Choice("skyMode","mag|面亮度","luminance|V 波段亮度","rate|光电子率","dose|每帧电子数","map|二维天光图","json|原生 JSON");
            if(mode=="json"){
                Input("skyJson","background",true,true);
                Hint("导入静态 background 对象或完整配置。支持 galactic、skyglow、stray 和三个地基模型，覆盖本页其他输入。");
                return;
            }
            switch(mode){
                case "mag":Input("sky","天光  ·  mag/arcsec²");break;
                case "luminance":Input("skyLuminance","亮度  ·  cd/m²");break;
                case "rate":Input("skyRate","光电子  ·  e⁻/px/s");break;
                case "dose":Input("skyDose","光电子  ·  e⁻/px/帧");break;
                case "map":
                    MapInput("skyMap","天光  ·  mag/arcsec²",inputs?.maps?.skyMap);
                    Hint("选用与探测器等大的二维 FITS / NPY。星等越小，天光越亮。");
                    break;
            }
            Hint("校验时按最终相机参数换算。背景均值是乘相对增益前的光电子数，不含暗电流和偏置。");
            Heading("人工天光与杂散光");
            Input("skyglow","总值  ·  mag/arcsec²");
            Hint("总值含自然天光，留空不增加人工光。填写时应小于或等于自然天光星等。");
            var stray=Choice("strayMode","off|无杂散光","rate|均匀叠加","map|二维杂散光图");
            if(stray=="rate")Input("strayRate","杂散光  ·  e⁻/px/s");
            if(stray=="map")MapInput("strayMap","杂散光  ·  e⁻/px/s",inputs?.maps?.strayMap);
            Heading("地基天空模型");
            if(form["siteMode"]=="tle" || form["siteMode"]=="twobody")
                Hint("当前为天基观测，请关闭以下三项。");
            else Hint("按每帧的观测时刻与地面站几何计算，模型贡献随条件变化。");
            Toggle("moon","月光  ·  Krisciunas–Schaefer");
            Toggle("twilight","晨昏  ·  Patat");
            Heading("白昼模型");
            Choice("daytime","none|关闭","perez|Perez","hosek-wilkie|Hosek–Wilkie");
        }
    }
}
