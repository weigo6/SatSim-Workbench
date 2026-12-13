using SatSimWorkbench;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using UnityEditor.Build;
using System.Linq;

public class SatSimWindow : EditorWindow
{
    WorkbenchView view;
    [MenuItem("Tools/SatSim/Workbench")]
    public static void Open(){
        var w=GetWindow<SatSimWindow>("SatSim");
        w.titleContent=new GUIContent("SatSim",Resources.Load<Texture2D>("SatSimUI/SatSimIcon"));
        w.minSize=new Vector2(900,580);
    }
    public void CreateGUI(){view=new WorkbenchView(rootVisualElement);}
    void Update(){view?.Tick();}
    void OnDisable(){view?.Dispose();view=null;}
}

public static class SatSimBuild
{
    const string Base="Assets/SatSimWorkbench/";
    const string Scene=Base+"Workbench.unity";
    [MenuItem("Tools/SatSim/Build Windows")]
    public static void Build(){
        if(!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene(Scene);
        var document=Object.FindFirstObjectByType<UIDocument>();
        if(!document || !document.panelSettings || !document.panelSettings.themeStyleSheet)
            throw new System.Exception("Missing SatSim panel or theme");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(Scene,true)};
        var icon=AssetDatabase.LoadAssetAtPath<Texture2D>(Base+"Resources/SatSimUI/SatSimIcon.png");
        if(!icon)throw new System.Exception("Missing SatSim application icon");
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown,new[]{icon},IconKind.Any);
        PlayerSettings.companyName="SatSim Tools";
        PlayerSettings.productName="SatSim";
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth=1440;
        PlayerSettings.defaultScreenHeight=900;
        PlayerSettings.resizableWindow=true;
        PlayerSettings.runInBackground=true;
        PlayerSettings.usePlayerLog=true;
        AssetDatabase.SaveAssets();
        // Keep the local PDB path out of release assemblies without changing editor debugging.
        var target=NamedBuildTarget.Standalone;
        var original=PlayerSettings.GetAdditionalCompilerArguments(target);
        try{
            var root=System.IO.Directory.GetParent(Application.dataPath).FullName;
            var map="/pathmap:\""+root.Replace("=", "==").Replace(",", ",,")+"=SatSim\"";
            PlayerSettings.SetAdditionalCompilerArguments(target,original.Append(map).ToArray());
            var report=BuildPipeline.BuildPlayer(new[]{Scene},"Build/SatSim.exe",
                BuildTarget.StandaloneWindows64,BuildOptions.None);
            if(report.summary.result!=BuildResult.Succeeded)throw new System.Exception("Windows build failed");
        }finally{
            PlayerSettings.SetAdditionalCompilerArguments(target,original);
            AssetDatabase.SaveAssets();
        }
        Debug.Log("SatSim build OK");
    }
}
