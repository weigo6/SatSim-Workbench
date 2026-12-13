using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SatSimWorkbench
{
    public static class Picker
    {
        public static string Json(bool save=false)=>Choose("JSON","json","",save);
        public static string Map(string current)=>Choose("FITS / NumPy","fits,fit,fts,npy",current);
        public static void Browse(string label,string extensions,string current,Action<string> receive,Action<string> error)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if(extensions==""){
                Folder(Directory.Exists(current)?current:"",receive,error);
                return;
            }
#endif
            string path=Choose(label,extensions,current);
            if(!string.IsNullOrEmpty(path))receive(path);
        }
        static string Choose(string label,string extensions,string current,bool save=false)
        {
            bool directory=extensions=="";
            string initial=Directory.Exists(current)?current:File.Exists(current)?Path.GetDirectoryName(current):"";
#if UNITY_EDITOR
            if(directory)return UnityEditor.EditorUtility.OpenFolderPanel("选择"+label,initial,"");
            if(save)return UnityEditor.EditorUtility.SaveFilePanel("保存方案",initial,"observation","json");
            return UnityEditor.EditorUtility.OpenFilePanelWithFilters("选择"+label,initial,
                new[]{label,extensions,"All","*"});
#elif UNITY_STANDALONE_WIN

            var buf=Marshal.AllocHGlobal(65536);
            var filter=Marshal.StringToHGlobalUni(label+"\0*."+extensions.Replace(",",";*.")+"\0\0");
            try{
                Marshal.WriteInt16(buf,0);
                var dialog=new OpenFile {size=Marshal.SizeOf<OpenFile>(), owner=GetActiveWindow(),filter=filter,
                    title=save?"保存方案":"选择"+label,initial=initial,file=buf,maxFile=32768,
                    flags=0x80000|0x8|0x800|(save?2:0x1000),ext=save?"json":null};
                bool ok=save?GetSaveFileNameW(ref dialog):GetOpenFileNameW(ref dialog);
                return ok?Marshal.PtrToStringUni(buf):"";
            }finally{Marshal.FreeHGlobal(filter);Marshal.FreeHGlobal(buf);}
#else
            throw new PlatformNotSupportedException();
#endif
        }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct OpenFile {
            public int size; public IntPtr owner, instance, filter, custom;
            public int maxCustom, index; public IntPtr file; public int maxFile;
            public IntPtr fileTitle; public int maxTitle; public string initial,title;
            public int flags; public short offset,extOffset; public string ext;
            public IntPtr user,hook,template,reserved; public int unused,flagsEx;
        }
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern bool GetOpenFileNameW(ref OpenFile dialog);
        [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern bool GetSaveFileNameW(ref OpenFile dialog);

        // IFileOpenDialog with FOS_PICKFOLDERS. Use the native ABI, as Mono's
        // generated COM wrappers vary between Windows player builds.
        [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved,uint mode);
        [DllImport("ole32.dll")] static extern void CoUninitialize();
        [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid cls,IntPtr outer,uint ctx,ref Guid iid,out IntPtr result);
        [DllImport("shell32.dll", CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IntPtr item);
        delegate int Pipe(IntPtr self,IntPtr value);
        delegate int Options(IntPtr self,uint value);
        delegate int Result(IntPtr self,out IntPtr item);
        delegate int DisplayName(IntPtr self,uint kind,out IntPtr name);
        delegate uint Release(IntPtr self);
        static T Method<T>(IntPtr obj,int index) where T:Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),IntPtr.Size*index));
        static void Free(IntPtr ptr){if(ptr!=IntPtr.Zero)Method<Release>(ptr,2)(ptr);}
        static void Folder(string initial,Action<string> receive,Action<string> error)
        {
            var owner=GetActiveWindow();
            var context=SynchronizationContext.Current;
            string selected="";
            Exception failure=null;
            var thread=new Thread(()=>{
                IntPtr dialog=IntPtr.Zero,first=IntPtr.Zero,result=IntPtr.Zero,path=IntPtr.Zero;
                int hr=CoInitializeEx(IntPtr.Zero,2);
                try{
                    Marshal.ThrowExceptionForHR(hr);
                    var cls=new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
                    var iid=new Guid("D57C7288-D4AD-4768-BE02-9D969532D960");
                    var shell=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
                    Marshal.ThrowExceptionForHR(CoCreateInstance(ref cls,IntPtr.Zero,1,ref iid,out dialog));
                    Marshal.ThrowExceptionForHR(Method<Options>(dialog,9)(dialog,0x20|0x40|0x800|0x8));
                    if(initial!="" && SHCreateItemFromParsingName(initial,IntPtr.Zero,ref shell,out first)>=0)
                        Method<Pipe>(dialog,12)(dialog,first);
                    int show=Method<Pipe>(dialog,3)(dialog,owner);
                    if(show==unchecked((int)0x800704C7))return;
                    Marshal.ThrowExceptionForHR(show);
                    Marshal.ThrowExceptionForHR(Method<Result>(dialog,20)(dialog,out result));
                    Marshal.ThrowExceptionForHR(Method<DisplayName>(result,5)(result,0x80058000,out path));
                    selected=Marshal.PtrToStringUni(path);
                }catch(Exception e){failure=e;}
                finally{
                    if(path!=IntPtr.Zero)Marshal.FreeCoTaskMem(path);
                    Free(result);Free(first);Free(dialog);
                    if(hr>=0)CoUninitialize();
                    context.Post(_=>{
                        if(failure!=null)error("无法打开文件夹选择器 · "+failure.Message);
                        else if(!string.IsNullOrEmpty(selected))receive(selected);
                    },null);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

        }
#endif
    }
}
