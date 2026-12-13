using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace SatSimWorkbench
{
    // Only local preferences may specify executable code and resources.
    [Serializable] public class Locations
    {
        public string python="",ephemeris="",catalog="",galaxy="",output="",cache="";
        public static readonly string[] Keys={"python","ephemeris","catalog","galaxy","output","cache"};
        public static readonly string[] Names={"Python 解释器","DE421 行星星历","SSTRC7 星表目录","银河全景图（可选）","输出目录","缓存目录"};
        public static readonly string[] Types={"exe","bsp","","png,jpg,jpeg","",""};
        static string Local=>Path.Combine(Application.persistentDataPath,"locations.json");
        public static Locations Defaults()=>JsonUtility.FromJson<Locations>(File.ReadAllText(Path.Combine(Form.AssetsPath,"paths.json")));
        public static Locations Read(){
            if(File.Exists(Local))return JsonUtility.FromJson<Locations>(File.ReadAllText(Local))??new Locations();
            return new Locations();
        }
        public string Get(string key)=>(string)typeof(Locations).GetField(key).GetValue(this)??"";
        public void Set(string key,string value)=>typeof(Locations).GetField(key).SetValue(this,value);
        public Locations Copy()=>(Locations)MemberwiseClone();
        public Locations Resolve(){
            var resolved=Defaults();
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
            foreach(var key in Keys){
                var custom=Get(key).Trim().Trim('"');
                var path=Environment.ExpandEnvironmentVariables(custom.Length==0?resolved.Get(key):custom);
                if(path.Length==0)continue;
                // Use the project or player directory, regardless of the launch directory.
                if(!Path.IsPathRooted(path))path=Path.Combine(root,path);
                if(!(path.StartsWith(@"\\") || (path.Length>2 && path[1]==':' && (path[2]=='\\' || path[2]=='/'))))
                    throw new IOException("请填写完整路径或相对路径");
                resolved.Set(key,Path.GetFullPath(path));
            }
            if(resolved.output=="")resolved.output=Path.Combine(root,"Runs");
            if(resolved.cache=="")resolved.cache=Path.Combine(resolved.output,".cache");
            return resolved;
        }
        public string Validate(){
            var bad=new List<string>();
            if(!File.Exists(python)||!python.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))bad.Add(Names[0]);
            if(!File.Exists(ephemeris)||!string.Equals(Path.GetFileName(ephemeris),"de421.bsp",StringComparison.OrdinalIgnoreCase))bad.Add(Names[1]);
            var index=Path.Combine(catalog,"sstrc.acc");
            if(!File.Exists(index)||new FileInfo(index).Length!=864000 || !File.Exists(Path.Combine(catalog,"s0000.cat")))bad.Add(Names[2]);
            if(File.Exists(output))bad.Add(Names[4]);
            if(File.Exists(cache))bad.Add(Names[5]);
            return string.Join("、",bad);
        }
        public void Save(){
            var resolved=Resolve();
            var errors=resolved.Validate();
            if(errors.Length!=0)throw new IOException("请检查 "+errors);
            Directory.CreateDirectory(resolved.output);
            Directory.CreateDirectory(resolved.cache);
            Directory.CreateDirectory(Application.persistentDataPath);
            File.WriteAllText(Local+".tmp",JsonUtility.ToJson(this,true));
            if(File.Exists(Local))File.Replace(Local+".tmp",Local,null);else File.Move(Local+".tmp",Local);
        }
    }
}
