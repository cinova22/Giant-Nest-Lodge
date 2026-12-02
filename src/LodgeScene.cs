using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using Awaken.TG.Assets;
using Awaken.TG.Graphics.Scene;
using Awaken.TG.Main.Scenes.SceneConstructors;
using Awaken.TG.Main.Scenes.SceneConstructors.AdditiveScenes;
using Awaken.TG.Main.Templates;
using Awaken.TG.Main.UI.TitleScreen.Loading;
using Awaken.TG.MVC.Domains;

namespace GiantNestLodge {
    // Only the lodge needs a runtime source. Vanilla maps keep their own Addressables operations.
    static class LodgeScene {
        internal const string Name = "Interior_GiantNestLodge";
        internal static SceneReference Reference { get { return SceneReference.ByName(Name); } }
        static readonly FieldInfo Registry = AccessTools.Field(typeof(SceneService),"HandleByName");
        static readonly FieldInfo Guard = AccessTools.Field(typeof(AdditiveScene),"defaultGuard");
        static readonly PropertyInfo SceneProperty = typeof(SceneInstance).GetProperty("Scene");
        static readonly FieldInfo SceneField = AccessTools.Field(typeof(SceneInstance),"m_Scene") ??
            AccessTools.Field(typeof(SceneInstance),"<Scene>k__BackingField");
        static SceneConfigs registered;
        static AsyncOperationHandle<SceneInstance> previousUnload;

        internal static void Install(Harmony harmony) {
            if (Registry == null || Guard == null || ((SceneProperty == null || SceneProperty.GetSetMethod(true) == null) && SceneField == null))
                throw new MissingMemberException("Lodge scene integration does not match the installed game assemblies.");
            var info=typeof(LoadingScreenUI).GetNestedType("LoadingOperationAdditionalInfo",BindingFlags.Public|BindingFlags.NonPublic);
            Patch(harmony, AccessTools.PropertyGetter(info,"UseFastTransition"),"ShowLoadingScreen",false);
            Patch(harmony, AccessTools.PropertyGetter(typeof(CommonReferences),"SceneConfigs"),"RegisterConfig",false);
            Patch(harmony, AccessTools.Method(typeof(Awaken.TG.Main.Localization.LocTerms),"GetSceneName"),"DisplayName",true);
            Patch(harmony, AccessTools.Method(typeof(Awaken.TG.Main.Saving.LoadSave),"TrySerialize"),"ReportIndoorSave",false);
            Patch(harmony, AccessTools.Method(typeof(SceneService),"AllSceneDomains"),"IncludeDomain",false);
            Patch(harmony, AccessTools.Method(typeof(SceneService),"LoadSceneAsync"),"Load",true);
            Patch(harmony, AccessTools.Method(typeof(SceneService),"UnloadSceneAsync"),"Unload",true);
        }
        static void Patch(Harmony h,MethodInfo method,string callback,bool before) {
            var patch = new HarmonyMethod(AccessTools.Method(typeof(LodgeScene),callback));
            h.Patch(method, before ? patch : null, before ? null : patch);
        }
        static void RegisterConfig(SceneConfigs __result) {
            if (!__result || registered == __result) return;
            var list = (List<SceneConfig>)__result.AllScenes;
            if (!list.Exists(delegate(SceneConfig c) { return c.sceneName == Name; }))
                list.Add(new SceneConfig { sceneName=Name, GUID="cd2b796744a94d429f8ba9ef17de0e14",
                    directory="GiantNestLodge", additive=true, openWorld=false, allowWyrdNight=false });
            registered=__result;
        }
        static void ShowLoadingScreen(ref bool __result) {
            if (LodgePlugin.Instance && LodgePlugin.Instance.UsingLodgeDoor) __result=false;
        }
        static bool DisplayName(SceneReference scene,ref string __result) {
            if(scene==null || scene.Name!=Name) return true;
            __result="Giant Nest Lodge"; return false;
        }
        static void ReportIndoorSave(Domain domain,bool __result) {
            if(SceneManager.GetSceneByName(Name).isLoaded)
                LodgePlugin.Log.LogInfo("Indoor save domain "+domain.FullName+" serialized="+__result);
        }
        static void IncludeDomain(ref Domain[] __result) {
            if (__result==null) return;
            var domain=Reference.Domain;
            if (Array.IndexOf(__result,domain)>=0) return;
            var copy=new Domain[__result.Length+1];
            Array.Copy(__result,copy,__result.Length);
            copy[copy.Length-1]=domain; __result=copy;
        }
        static Dictionary<string,SceneLoadOperation> Operations {
            get { return (Dictionary<string,SceneLoadOperation>)Registry.GetValue(null); }
        }
        internal static bool IsInitialized {
            get {
                SceneLoadOperation op;
                return Operations.TryGetValue(Name,out op) && op.IsInitialized;
            }
        }
        static bool Load(SceneReference sceneRef,ref SceneLoadOperation __result) {
            if (sceneRef == null || sceneRef.Name != Name) return true;
            if (Operations.TryGetValue(Name,out __result)) return false;
            ReleaseUnload();
            Scene scene=SceneManager.CreateScene(Name);
            var root=new GameObject(Name);
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root,scene);
            try {
                var indoor=root.AddComponent<AdditiveScene>();
                Guard.SetValue(indoor,new TemplateReference());
                // Build collision before Start tells the game that it can restore the hero.
                LodgePlugin.Instance.BuildInterior(scene);
                object boxed=new SceneInstance();
                if (SceneProperty!=null && SceneProperty.GetSetMethod(true)!=null)
                    SceneProperty.SetValue(boxed,scene,null);
                else SceneField.SetValue(boxed,scene);
                var handle=Addressables.ResourceManager.CreateCompletedOperation((SceneInstance)boxed,(string)null);
                __result=new SceneLoadOperation(Name,handle,false);
                Operations.Add(Name,__result);
                root.SetActive(true);
            } catch {
                SceneLoadOperation partial;
                if (Operations.TryGetValue(Name,out partial)) {
                    Operations.Remove(Name);
                    Addressables.Release(partial.handle);
                }
                SceneManager.UnloadSceneAsync(scene);
                throw;
            }
            return false;
        }
        static bool Unload(SceneReference sceneRef,ref SceneLoadOperation __result) {
            if (sceneRef==null || sceneRef.Name!=Name) return true;
            var op=Operations[Name];
            // Native loading waits on this handle before bringing the previous map back.
            var unloading=SceneManager.UnloadSceneAsync(sceneRef.LoadedScene);
            if (unloading==null) throw new InvalidOperationException("Unity refused to unload the lodge.");
            ReleaseUnload();
            previousUnload=Addressables.ResourceManager.StartOperation(new WaitForUnload(unloading),default(AsyncOperationHandle));
            __result=new SceneLoadOperation(Name,previousUnload,true);
            Operations.Remove(Name);
            Addressables.Release(op.handle);
            return false;
        }
        internal static void ReleaseUnload() {
            if (previousUnload.IsValid() && previousUnload.IsDone) Addressables.Release(previousUnload);
            previousUnload=default(AsyncOperationHandle<SceneInstance>);
        }
        sealed class WaitForUnload : AsyncOperationBase<SceneInstance> {
            readonly AsyncOperation unloading;
            internal WaitForUnload(AsyncOperation unloading) { this.unloading=unloading; }
            protected override void Execute() {
                if (unloading.isDone) Finish(unloading);
                else unloading.completed+=Finish;
            }
            void Finish(AsyncOperation op) {
                op.completed-=Finish;
                Complete(default(SceneInstance),true,(string)null);
            }
        }
    }
}
