using System;
using System.Collections.Generic;
using UnityEngine;
using Awaken.ECS.DrakeRenderer.Authoring;

namespace GiantNestLodge {
    internal static class LodgePicking {
        internal static Camera CameraForView() {
            var cameras=Camera.allCameras; Camera named=null;
            foreach(var c in cameras) {
                if(!c.isActiveAndEnabled || c.targetTexture) continue;
                if(c.name.IndexOf("freecam",StringComparison.OrdinalIgnoreCase)>=0) return c;
                if(c.name=="MainCamera" && c.transform.parent && c.transform.parent.name=="Cameras") named=c;
            }
            return named ? named : Camera.main;
        }
        internal sealed class Hit {
            internal Transform t;
            internal float distance;
            internal bool boundsOnly,proxy;
            internal Mesh mesh; internal Matrix4x4 inverse;
        }
        static int Compare(Hit a,Hit b) {
            if(a.proxy!=b.proxy) return a.proxy ? 1 : -1;
            return a.distance.CompareTo(b.distance);
        }
        static float Triangle(Vector3 o,Vector3 d,Vector3 a,Vector3 b,Vector3 c) {
            var e=b-a; var f=c-a; var p=Vector3.Cross(d,f); float det=Vector3.Dot(e,p);
            if(Mathf.Abs(det)<1e-8f) return float.PositiveInfinity;
            var t=o-a; float u=Vector3.Dot(t,p)/det;
            if(u<0 || u>1) return float.PositiveInfinity;
            var q=Vector3.Cross(t,e); float v=Vector3.Dot(d,q)/det;
            if(v<0 || u+v>1) return float.PositiveInfinity;
            float depth=Vector3.Dot(f,q)/det;
            return depth>=0 ? depth : float.PositiveInfinity;
        }
        static bool entityWarningLogged;
        internal static List<Hit> Pick(LodgeBuilder site,Ray ray) {
            var hits=new List<Hit>(); var seen=new HashSet<Transform>();
            var roots=new List<Transform>{site.Root};
            if(site.Editor) roots.AddRange(site.Editor.PickRoots());
            try {LodgeRendering.PickEntities(roots,ray,hits,seen);}
            catch(Exception ex) {
                if(!entityWarningLogged) {entityWarningLogged=true;LodgePlugin.Log.LogWarning("Live Drake pick data unavailable: "+ex.Message);}
            }
            var loadedMeshes=new Dictionary<string,Mesh>(StringComparer.Ordinal);
            var runtime=DrakeRendererManager.Instance;
            if(runtime!=null) foreach(var entry in runtime.LoadingManager.MeshLoadingData) {
                var h=entry.loadingHandle;
                if(!string.IsNullOrEmpty(entry.key) && h.IsValid() && h.IsDone &&
                    h.Status==UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded && h.Result)
                    loadedMeshes[entry.key]=h.Result;
            }
            foreach(var root in roots) {
                if(!root) continue;
                foreach(var r in root.GetComponentsInChildren<MeshRenderer>(false)) {
                    float dist;
                    if(!r.enabled || r.forceRenderingOff || seen.Contains(r.transform) || !r.bounds.IntersectRay(ray,out dist)) continue;
                    var f=r.GetComponent<MeshFilter>(); if(!f || !f.sharedMesh) continue;
                    var mesh=f.sharedMesh; bool approximate=!mesh.isReadable;
                    for(int i=0;!approximate && i<mesh.subMeshCount;i++) approximate=mesh.GetTopology(i)!=MeshTopology.Triangles;
                    if(!approximate) {
                        var m=r.worldToLocalMatrix; var o=m.MultiplyPoint3x4(ray.origin); var d=m.MultiplyVector(ray.direction);
                        var pts=mesh.vertices; var indices=mesh.triangles; dist=float.PositiveInfinity;
                        for(int j=0;j+2<indices.Length;j+=3) dist=Mathf.Min(dist,Triangle(o,d,pts[indices[j]],pts[indices[j+1]],pts[indices[j+2]]));
                        if(float.IsInfinity(dist)) continue;
                    }
                    seen.Add(r.transform); hits.Add(new Hit{t=r.transform,distance=dist,boundsOnly=approximate,mesh=mesh,inverse=r.worldToLocalMatrix});
                }
                foreach(var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(false)) {
                    float dist;
                    if(skinned.enabled && !skinned.forceRenderingOff && skinned.bounds.IntersectRay(ray,out dist) && seen.Add(skinned.transform))
                        hits.Add(new Hit{t=skinned.transform,distance=dist,boundsOnly=true});
                }
                foreach(var drake in root.GetComponentsInChildren<DrakeMeshRenderer>(false)) {
                    if(seen.Contains(drake.transform)) continue;
                    var b=drake.WorldBounds;
                    var bounds=new Bounds(); bounds.SetMinMax(new Vector3(b.Min.x,b.Min.y,b.Min.z),new Vector3(b.Max.x,b.Max.y,b.Max.z));
                    Matrix4x4 localToWorld=drake.LocalToWorld;
                    var reference=drake.MeshReference; var mesh=reference==null ? null : reference.Asset as Mesh;
                    if(!mesh && reference!=null) loadedMeshes.TryGetValue(Convert.ToString(reference.RuntimeKey)??"",out mesh);
                    var inverse=localToWorld.inverse; float dist;
                    if(mesh) {
                        var direction=inverse.MultiplyVector(ray.direction);
                        if(direction.sqrMagnitude<1e-10f || !mesh.bounds.IntersectRay(new Ray(inverse.MultiplyPoint3x4(ray.origin),direction),out dist)) continue;
                        dist/=direction.magnitude;
                    } else if(!bounds.IntersectRay(ray,out dist)) continue;
                    seen.Add(drake.transform); hits.Add(new Hit{t=drake.transform,distance=dist,boundsOnly=true,mesh=mesh,inverse=inverse});
                }
                foreach(var shape in root.GetComponentsInChildren<Collider>(false)) {
                    RaycastHit hit;
                    if(!shape.enabled || !shape.Raycast(ray,out hit,250f)) continue;
                    var part=shape.transform;
                    while(part && part!=root && !part.GetComponentInChildren<Renderer>(true) &&
                        !part.GetComponentInChildren<DrakeMeshRenderer>(true)) part=part.parent;
                    if(part && part!=site.Root && seen.Add(part))
                        hits.Add(new Hit{t=part,distance=hit.distance,boundsOnly=true,proxy=true});
                }
            }
            // Some native Location views have ECS geometry and only authored interaction
            // colliders in the GameObject tree. Restrict these probes to our registered hosts.
            if(site.Editor) foreach(var host in site.Editor.FunctionalHosts()) {
                float nearest=float.PositiveInfinity;
                foreach(var c in host.GetComponentsInChildren<Collider>(false)) {
                    RaycastHit hit;
                    if(c.enabled && c.Raycast(ray,out hit,250f)) nearest=Mathf.Min(nearest,hit.distance);
                }
                if(float.IsInfinity(nearest)) {
                    Bounds local; float distance;
                    if(NativeBounds.Local(host,out local)) {
                        var matrix=host.worldToLocalMatrix;
                        var direction=matrix.MultiplyVector(ray.direction);
                        if(direction.sqrMagnitude>1e-10f && local.IntersectRay(new Ray(matrix.MultiplyPoint3x4(ray.origin),direction),out distance))
                            nearest=distance/direction.magnitude;
                    }
                }
                if(!float.IsInfinity(nearest) && seen.Add(host)) hits.Add(new Hit{t=host,distance=nearest,boundsOnly=true,proxy=true});
            }
            hits.Sort(Compare); return hits;
        }
        // Refine only broad-phase candidates, on a click. Reuse the collision position/index reader across vertex streams and index widths. Other native formats retain labelled bounds hits.
        internal static void Refine(List<Hit> hits,Ray ray,Action update) {
            var grouped=new Dictionary<Mesh,List<Hit>>();
            foreach(var h in hits) if(h.boundsOnly && h.mesh && h.mesh.vertexCount<=100000) {
                List<Hit> list;
                if(!grouped.TryGetValue(h.mesh,out list)) grouped.Add(h.mesh,list=new List<Hit>());
                list.Add(h);
            }
            foreach(var pair in grouped) {
                var group=pair.Value;
                var mesh=pair.Key;
                bool triangles=true;
                for(int i=0;i<mesh.subMeshCount;i++) if(mesh.GetTopology(i)!=MeshTopology.Triangles) triangles=false;
                if(!triangles) continue;
                Action<Vector3[],int[]> refine=delegate(Vector3[] points,int[] indices) {
                    foreach(var hit in group) {
                        var o=hit.inverse.MultiplyPoint3x4(ray.origin); var d=hit.inverse.MultiplyVector(ray.direction);
                        float closest=float.PositiveInfinity;
                        for(int i=0;i+2<indices.Length;i+=3) closest=Mathf.Min(closest,Triangle(o,d,points[indices[i]],
                            points[indices[i+1]],points[indices[i+2]]));
                        if(float.IsInfinity(closest)) hits.Remove(hit);
                        else { hit.distance=closest; hit.boundsOnly=false; }
                    }
                    hits.Sort(Compare); update();
                };
                if(mesh.isReadable) refine(mesh.vertices,mesh.triangles);
                else LodgeCollision.ReadPositions(mesh,refine,delegate(string ignored){});
            }
        }
    }
    public sealed partial class LodgePanel {
        List<LodgePicking.Hit> hits=new List<LodgePicking.Hit>();
        bool picking,childPick; int hitIndex;
        GameObject picked;
        internal static bool StandaloneOpen {get; private set;}
        CursorLockMode oldLock; bool oldCursor;
        static LodgePanel panel;
        BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut> openKey;
        int toggledFrame=-1;
        bool keyLatched;
        static int releaseFrame=-1;
        static bool releaseKey,releaseClick;
        int sampledFrame=-1;
        bool sampledPress;

        KeyCode auditedKey=KeyCode.None;
        string bindingStatus="";
        void Awake() {
            panel=this;
            var legacy=new BepInEx.Configuration.KeyboardShortcut(KeyCode.L,KeyCode.LeftControl,KeyCode.LeftShift);
            openKey=LodgePlugin.Instance.Config.Bind("Editing","ToolsShortcut",
                new BepInEx.Configuration.KeyboardShortcut(KeyCode.ScrollLock),"Toggle Lodge Tools near the lodge. Default: Scroll Lock.");
            if(openKey.Value.Equals(legacy)) openKey.Value=new BepInEx.Configuration.KeyboardShortcut(KeyCode.ScrollLock);
        }
        void AuditKey() {
            if(!Rewired.ReInput.isReady || auditedKey==openKey.Value.MainKey) return;
            auditedKey=openKey.Value.MainKey;
            int maps=0; var conflicts=new HashSet<int>();
            foreach(var player in Rewired.ReInput.players.AllPlayers)
                foreach(var map in player.controllers.maps.GetMaps(Rewired.ControllerType.Keyboard,0)) {
                    maps++;
                    foreach(var binding in map.AllMaps) if(string.Equals(binding.keyCode.ToString(),auditedKey.ToString(),StringComparison.OrdinalIgnoreCase)) conflicts.Add(binding.actionId);
                }
            bindingStatus=conflicts.Count>0 ? "Warning: "+auditedKey+" also maps to Rewired actions "+string.Join(", ",new List<int>(conflicts).ConvertAll(i=>i.ToString()).ToArray()) :
                maps>0 ? auditedKey+" unassigned in "+maps+" loaded keyboard maps." : "Warning: keyboard maps unavailable.";
            LodgePlugin.Log.LogInfo(bindingStatus);
        }
        bool Pressed() {
            if(sampledFrame!=Time.frameCount) {sampledFrame=Time.frameCount; sampledPress=ReadPress();}
            return sampledPress;
        }
        bool ReadPress() {
            var key=openKey.Value.MainKey;
            if(key==KeyCode.None || !Input.GetKeyDown(key)) return false;
            foreach(var modifier in openKey.Value.Modifiers) if(!Input.GetKey(modifier)) return false;
            return true;
        }
        internal static bool OpeningOrClosing() {
            if(releaseKey && (!panel || !Input.GetKey(panel.openKey.Value.MainKey))) releaseKey=false;
            if(releaseClick && !Input.GetMouseButton(0)) releaseClick=false;
            return releaseKey || releaseClick || Time.frameCount<=releaseFrame || (panel && LodgePlugin.Instance && LodgePlugin.Instance.VisibleSite!=null && panel.Pressed());
        }
        void ToggleTools() {
            if(toggledFrame==Time.frameCount || keyLatched) return;
            toggledFrame=Time.frameCount; keyLatched=true;rebuildGui=true;
            if(StandaloneOpen) { CloseStandalone(); expanded=false; }
            else { oldLock=Cursor.lockState; oldCursor=Cursor.visible; StandaloneOpen=true; expanded=true; Cursor.SetCursor(null,Vector2.zero,CursorMode.Auto); SetEditorCursor(); }
        }
        static void SetEditorCursor() { Cursor.lockState=CursorLockMode.None; Cursor.visible=true; }
        void CloseStandalone() {
            if(!StandaloneOpen) return;
            StandaloneOpen=false; releaseFrame=Time.frameCount+1;
            releaseKey=openKey.Value.MainKey!=KeyCode.None && Input.GetKey(openKey.Value.MainKey);
            releaseClick=Input.GetMouseButton(0);
            Cursor.lockState=oldLock; Cursor.visible=oldCursor;
            LodgeInput.RestoreNativeCursor();
        }
        void OnDestroy() {
            ClearAsset(); CloseStandalone(); if(panel==this) panel=null;
            if(diagnostic) Destroy(diagnostic);
            if(skin) Destroy(skin); foreach(var t in swatches) if(t) Destroy(t);
        }
        void OnApplicationFocus(bool focused) {
            if(!focused && StandaloneOpen) {CloseStandalone();expanded=false;keyLatched=false;}
        }
        void LateUpdate() { if(StandaloneOpen) SetEditorCursor(); }
        void UpdateStandalone(LodgeBuilder site) {
            if(site==null) { CloseStandalone(); return; }
            try { AuditKey(); }
            catch(Exception ex) {bindingStatus="Warning: could not inspect keyboard maps. "+ex.Message;LodgePlugin.Log.LogWarning(bindingStatus);}
            if(!Input.GetKey(openKey.Value.MainKey)) keyLatched=false;
            if(Pressed()) ToggleTools();
            if(StandaloneOpen) SetEditorCursor();
        }
        void PickEvent(float scale) {
            var e=Event.current;
            if(!picking || e.type!=EventType.MouseDown || rect.Contains(e.mousePosition/scale)) return;
            picking=false;
            if(e.button==0) {
                var camera=LodgePicking.CameraForView();
                if(camera) {
                    var point=Input.mousePosition;
                    var ray=camera.ScreenPointToRay(point);
                    var results=LodgePicking.Pick(shown,ray); hits=results; hitIndex=0; ChooseHit();var initial=picked;
                    LodgePicking.Refine(results,ray,delegate {
                        if(this && picked==initial && hits==results && shown!=null && hitIndex==0 && LodgeInput.ExplorerOpen()) {ChooseHit();initial=picked;}
                    });
                }
            }
            e.Use();
        }
        void ChooseHit() {
            if(hits.Count==0) {message="No lodge surface under the cursor. Selection retained.";return;}
            hitIndex=Mathf.Clamp(hitIndex,0,hits.Count-1); var h=hits[hitIndex]; if(!h.t) return; var t=h.t;
            var ed=shown.Editor;
            var f=shown.Finishes.Faces.Find(delegate(LodgeFinishes.Face face){return face.r && face.r.transform==t;});
            if(f!=null) { group=f.group;piece=f.id;uvTarget=null; }
            if(ed) {
                string id=ed.IdOf(t.gameObject);
                if(id.Length>0) { ed.Select(id); if(!childPick && ed.Selected) t=ed.Selected.transform; }
            } else if(!childPick && shown.AtticAssembly && t.IsChildOf(shown.AtticAssembly)) t=shown.AtticAssembly;
            SetTarget(t.gameObject); if(ed && f==null) tab=0; message=t.name+" · "+(h.boundsOnly ? "renderer bounds" : "triangle")+" · hit "+(hitIndex+1)+"/"+hits.Count;
        }
        GameObject poseTarget;
        string[] posText=new string[3],rotText=new string[3],sizeText=new string[3];
        bool numericPose;
        static string[] XYZ(Vector3 p) { return new[]{Number(p.x),Number(p.y),Number(p.z)}; }
        static Vector3 XYZ(string[] s) {
            var v=new Vector3(ReadNumber(s[0]),ReadNumber(s[1]),ReadNumber(s[2]));
            if(!LayoutFile.Finite(v.x,v.y,v.z)) throw new FormatException("Pose values must be finite.");
            return v;
        }
        void PoseControls(GameObject target) {
            if(!target) return;
            numericPose=GUILayout.Toggle(numericPose,"Edit local pose · "+target.name);
            if(!numericPose) return;
            var t=target.transform;
            bool refresh=ActionButton("Read current local pose");
            if(poseTarget!=target || refresh) {
                poseTarget=target; posText=XYZ(t.localPosition); rotText=XYZ(t.localEulerAngles); sizeText=XYZ(t.localScale);
            }
            Fields(new[]{"Position X","Y","Z"},posText);
            Fields(new[]{"Degrees X","Y","Z"},rotText);
            Fields(new[]{"Scale X","Y","Z"},sizeText);
            if(ActionButton("Apply local pose")) {
                var p=XYZ(posText);var r=XYZ(rotText);var s=XYZ(sizeText);
                if(s.x<=0 || s.y<=0 || s.z<=0) throw new ArgumentException("Use positive scales.");
                if(shown.Editor) shown.Editor.Checkpoint();
                if(shown.Editor) shown.Editor.SetLocalPose(t,p,Quaternion.Euler(r),s);
                else {t.localPosition=p;t.localRotation=Quaternion.Euler(r);t.localScale=s;}
                Physics.SyncTransforms(); SetMessage("Applied. Export the layout or exterior snapshot to keep it.",Outcome.Success);
            }
        }

        void PickControls() {
            childPick=GUILayout.Toggle(childPick,"Pick individual child");
            using(new GUILayout.HorizontalScope()) {
                if(ActionButton(picking ? "Cancel pick" : "Pick in world")) picking=!picking;
                if(hits.Count>1 && ActionButton("Next hit")) { hitIndex=(hitIndex+1)%hits.Count; ChooseHit(); }
                if(picked) AdvancedInspection(picked);
            }
            if(picking) GUILayout.Label("Click a lodge surface outside this panel.");
        }
        GUISkin skin; readonly List<Texture2D> swatches=new List<Texture2D>();
        Texture2D Swatch(Color32 c) {
            var t=new Texture2D(1,1,TextureFormat.RGBA32,false); t.SetPixel(0,0,c); t.Apply(); swatches.Add(t); return t;
        }
        static void Paint(GUIStyleState state,Texture2D t,Color text) {
            state.background=t; state.textColor=text;
        }
        void EnsureSkin() {
            if(skin) return;
            skin=Instantiate(GUI.skin);
            var bg=Swatch(new Color32(29,31,34,255)); var fill=Swatch(new Color32(52,55,61,255));
            var hover=Swatch(new Color32(70,81,92,255)); var on=Swatch(new Color32(39,92,109,255));
            var field=Swatch(new Color32(19,21,24,255));
            foreach(var style in new[]{skin.window,skin.box,skin.button,skin.textField,skin.textArea,skin.toggle,skin.label}) {
                var baseColor=style==skin.window || style==skin.box || style==skin.label ? bg : style==skin.textField || style==skin.textArea ? field : fill;
                Paint(style.normal,baseColor,Color.white); Paint(style.hover,style==skin.window ? bg : hover,Color.white);
                Paint(style.focused,baseColor,Color.white); Paint(style.active,style==skin.window ? bg : on,Color.white);
                Paint(style.onNormal,style==skin.window ? bg : on,Color.white); Paint(style.onHover,style==skin.window ? bg : on,Color.white);
                Paint(style.onFocused,style==skin.window ? bg : on,Color.white); Paint(style.onActive,style==skin.window ? bg : on,Color.white);
                style.border=new RectOffset(); style.wordWrap=true;
            }
        }
    }
}
