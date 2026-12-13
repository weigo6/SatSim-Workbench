using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SatSimWorkbench
{
    [Serializable] public class Field { public string key, value; }
    [Serializable] public class Form
    {
        public List<Field> items;
        static readonly string[] mapKeys={"gainMap","biasMap","darkMap","skyMap","strayMap"};
        public string this[string key] {
            get => items.First(p => p.key == key).value;
            set => items.First(p => p.key == key).value = value;
        }
        public static string AssetsPath => Path.Combine(Application.streamingAssetsPath,"SatSimWorkbench");
        public static Form Load(string path=null)
        {
            var data=JsonUtility.FromJson<Form>(File.ReadAllText(Path.Combine(AssetsPath,"defaults.json")));
            if (path!=null)
            {
                var saved=JsonUtility.FromJson<Form>(File.ReadAllText(path));
                if (saved?.items==null || !saved.items.Any(x=>x.key=="siteMode"))
                    throw new InvalidDataException("请选择工作台方案或 request.json。原生片段请在各设置页导入。");
                foreach (var entry in saved.items)
                    if (data.items.Any(x=>x.key==entry.key))
                        data[entry.key]=entry.value;
                foreach(var key in mapKeys)
                    if(!string.IsNullOrWhiteSpace(data[key]) && !Path.IsPathRooted(data[key]))
                        data[key]=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),data[key]));
            }
            return data;
        }
        public void Save(string file) => File.WriteAllText(file,JsonUtility.ToJson(this,true),new UTF8Encoding(false));
    }
    [Serializable] public class Frame
    {
        public string stem, utc;
        public int width,height,stars,targets;
        public double peak,median,ra,dec,skyElectrons;
    }
    [Serializable] class MapSummary { public string source; public double minimum,mean,maximum; }
    [Serializable] class Maps { public MapSummary gainMap,biasMap,darkMap,skyMap,strayMap; }
    [Serializable] class InputSummary {
        public Maps maps;
        public int width,height,mapCount;
        public double staticMeanElectrons;
    }
    [Serializable] public class Result { public string device; public Frame[] frames; public bool enhanced; public float seconds; }
    [Serializable] class ProgressData { public string message; }

    public sealed class Job : IDisposable
    {
        public string Folder {get;private set;}
        public bool Checking {get;private set;}
        public bool Cancelled {get;private set;}
        Process child;
        Thread stderr,stdout;
        readonly Stopwatch timer=new Stopwatch();
        readonly StringBuilder log=new StringBuilder();
        public void Start(Form data,Locations locations,bool check)
        {
            var errors=locations.Validate();
            if(errors.Length>0)throw new InvalidDataException("请检查路径设置 · "+errors);
            var exe=locations.python;
            Checking=check;
            Folder=Path.Combine(locations.output,(check?"Check-":"Run-")+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(Folder);
            var request=new Form{items=new List<Field>(data.items)};
            foreach(var key in new[]{"ephemeris","catalog","cache"})
                request.items.Add(new Field{key=key,value=locations.Get(key)});
            request.Save(Path.Combine(Folder,"request.json"));
            string script=Path.Combine(Form.AssetsPath,"worker.py");
            child=new Process {StartInfo=new ProcessStartInfo(exe,"-I -B -X utf8 \""+script+"\" \""+Folder+"\""+(check?" --check":"")){
                UseShellExecute=false, CreateNoWindow=true,WorkingDirectory=Folder,
                RedirectStandardError=true,RedirectStandardOutput=true,StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8}};
            child.Start();
            stderr=ReadLog(child.StandardError);
            stdout=ReadLog(child.StandardOutput);
            timer.Start();
        }
        // Both pipes must drain while Python runs. Finish both readers before releasing the process.
        Thread ReadLog(StreamReader stream)
        {
            var reader=new Thread(()=>{
                try{
                    string line;
                    while((line=stream.ReadLine())!=null)
                        lock(log) log.AppendLine(line);
                }catch(ObjectDisposedException){}catch(IOException){}
            }){IsBackground=true};
            reader.Start();
            return reader;
        }
        public string Progress()
        {
            string s="正在校验观测参数";
            try {
                var path=Path.Combine(Folder,"progress.json");
                if(File.Exists(path)) s=JsonUtility.FromJson<ProgressData>(File.ReadAllText(path)).message;
            } catch(IOException) {}
            return (Cancelled?"正在取消任务":s)+"    "+timer.Elapsed.TotalSeconds.ToString("F1")+" s";
        }
        public bool Finished => child.HasExited;
        public void Verify()
        {
            child.WaitForExit();
            stderr.Join();stdout.Join();
            lock(log) File.WriteAllText(Path.Combine(Folder,"engine.log"),log.ToString());
            if(Cancelled) return;
            if(child.ExitCode!=0 || !File.Exists(Path.Combine(Folder,Checking?"satsim-input.json":"result.json"))){
                var file=Path.Combine(Folder,"error.txt");
                throw new Exception(File.Exists(file)?File.ReadAllText(file):"进程异常退出，请检查 engine.log");
            }
        }
        public void Cancel()
        {
            if(child!=null && !child.HasExited){
                File.WriteAllText(Path.Combine(Folder,"cancel.flag"),"cancel");
                Cancelled=true;
            }
        }
        public void Dispose(){ child?.Dispose(); child=null; }
    }

}
