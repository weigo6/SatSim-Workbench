using UnityEngine;
using UnityEngine.UIElements;
using System;
using System.IO;
using System.Collections;

namespace SatSimWorkbench
{
    [RequireComponent(typeof(UIDocument))]
    public class Workbench : MonoBehaviour
    {
        WorkbenchView view;
        void OnEnable(){
            Application.runInBackground=true;
            Application.targetFrameRate=60;
            var host=GetComponent<UIDocument>().rootVisualElement;
            host.style.flexGrow=1;
            host.style.width=Length.Percent(100);
            host.style.height=Length.Percent(100);
            var canvas=GetComponent<Canvas>()??gameObject.AddComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=-1;
            view=new WorkbenchView(host);
            if(Array.Exists(Environment.GetCommandLineArgs(),x=>x=="-satsim-smoke"))
                StartCoroutine(Smoke());
        }
        void Update()=>view?.Tick();
        void OnDisable(){view?.Dispose();view=null;}
        IEnumerator Smoke(){
            yield return null;
            try{view.Submit(false);}
            catch(Exception error){
                Debug.LogException(error);
                Application.Quit(2);
                yield break;
            }
            while(view.Busy)yield return null;
            bool success=File.Exists(Path.Combine(view.LastFolder,"result.json"));
            Debug.Log("SatSim smoke: "+success+" "+view.LastFolder);
            Application.Quit(success?0:1);
        }
    }
}
