using System;
using System.Reflection;
using HarmonyLib;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace GiantNestLodge {
    internal enum Outcome { Info, Success, Warning, Unavailable, Error }
    public sealed partial class LodgePanel : MonoBehaviour {
        bool expanded,checkedInspector;
        string discardRow;
        int tab;
        string category="Furniture", catalogGuid="", group="Walls", piece="", finish="", guid="";
        string picker="",query="",uvTarget=null;
        string[] uv={"1","1","0","0","0"}, offset={"0","0","0"};
        Vector2 windowScroll, listScroll;
        bool showArrival;
        Vector3 marker; bool markerValid;
        static string Number(float n) { return n.ToString("R",CultureInfo.InvariantCulture); }
        static float ReadNumber(string text) { return float.Parse(text,NumberStyles.Float,CultureInfo.InvariantCulture); }
        string textMessage="",keyHeld="";
        Outcome messageKind;
        string message {get { return textMessage; } set {SetMessage(value,Outcome.Info);} }
        void SetMessage(string text,Outcome kind) {if(textMessage!=text || messageKind!=kind) rebuildGui=true;
            textMessage=text??"";messageKind=kind;}
        Rect rect=new Rect(12,76,420,100);
        LodgeBuilder shown;
        MethodInfo inspect;
        readonly string[] categories={"Furniture","Textiles","Storage","Kitchen","Clutter","Lights"};
        void Update() {
            var site=LodgePlugin.Instance ? LodgePlugin.Instance.VisibleSite : null;
            UpdateStandalone(site);
            if(shown!=site || (shown!=null && !LodgeInput.ExplorerOpen())) {
                if(shown!=null && shown.Finishes && shown.Finishes.Pending) shown.Finishes.Cancel();
                if(shown!=site) { lastEditorVersion=-1; ClearAsset(); selectionOwner=null; marked.Clear(); slotOwner=null; hits.Clear(); picked=null; picking=false; expanded=StandaloneOpen; message=""; picker=""; piece=""; showArrival=false;
                    group="Walls"; finish=""; uvTarget=null; SetUV(null);
                    if(site!=null) { var v=LodgePlugin.Instance.ArrivalOffset; offset=new[]{Number(v.x),Number(v.y),Number(v.z)}; } }
                shown=site;
            }
            if(!LodgeInput.ExplorerOpen() && preview) { epoch++; Destroy(preview); }
            if(!Application.isFocused) keyHeld="";
        }
        // Unwind our managed scope objects normally before giving control back to
        // GUILayout.Window. Unity's own ExitGUI state can bypass scope cleanup.
        sealed class RefreshWindow : Exception {}
        bool rebuildGui;
        string lastGuiError;
        bool ActionButton(string label,params GUILayoutOption[] options) {
            if(!GUILayout.Button(label,options)) return false;
            rebuildGui=true;return true;
        }
        void OnGUI() {
            var plugin=LodgePlugin.Instance;
            if(!plugin || plugin.VisibleSite==null) return;
            var ev=Event.current;
            if(ev.type==EventType.Layout) rebuildGui=false;

            if(ev.rawType==EventType.KeyUp && ev.keyCode==openKey.Value.MainKey) keyLatched=false;
            if(ev.type==EventType.KeyDown && ev.keyCode!=KeyCode.None && ev.keyCode==openKey.Value.MainKey && LodgeInput.MatchEvent(openKey.Value,ev)) {
                ToggleTools(); ev.Use(); return;
            }
            if(!LodgeInput.ExplorerOpen() && Cursor.visible && Cursor.lockState==CursorLockMode.None &&
                GUI.Button(new Rect(12,76,180,36),"Open Lodge Tools")) { keyLatched=false; ToggleTools(); return; }
            var shortcut=LodgeInput.ExportShortcut.Value;
            if(ev.rawType==EventType.KeyUp && ev.keyCode.ToString()==keyHeld) keyHeld="";
            if(ev.rawType==EventType.KeyDown && ev.keyCode!=KeyCode.None && ev.keyCode==shortcut.MainKey &&
                string.IsNullOrEmpty(keyHeld) && LodgeInput.MatchEvent(shortcut,ev)) {
                keyHeld=ev.keyCode.ToString(); plugin.ExportVisible();
            }
            if(!LodgeInput.ExplorerOpen() || shown!=plugin.VisibleSite || (rebuildGui && ev.type!=EventType.Layout)) return;
            var old=GUI.matrix; float scale=Mathf.Clamp(Screen.height/1000f,1,2.5f);
            if(expanded) PickEvent(scale);
            EnsureSkin(); var priorSkin=GUI.skin; GUI.skin=skin;
            GUI.matrix=Matrix4x4.Scale(Vector3.one*scale);
            try {
                var camera=expanded && showArrival ? LodgePicking.CameraForView() : null;
                if(expanded && !shown.Editor && showArrival && markerValid && camera) {
                    var screen=camera.WorldToScreenPoint(marker);
                    if(screen.z>0) GUI.Box(new Rect(screen.x/scale-42,(Screen.height-screen.y)/scale-12,84,24),"+ Arrival");
                }
                if(!expanded) {
                    if(GUI.Button(new Rect(rect.x,rect.y,145,34),"Lodge tools")) {expanded=true;rebuildGui=true;}
                } else {
                    rect.height=Mathf.Min(680f,Screen.height/scale-32f);
                    rect=GUILayout.Window(GetInstanceID(),rect,Draw,shown.Editor ? "Giant Nest · Interior" : "Giant Nest · Exterior",GUILayout.Width(420),GUILayout.Height(rect.height));
                    rect.x=Mathf.Clamp(rect.x,0,Mathf.Max(0,Screen.width/scale-rect.width));
                    rect.y=Mathf.Clamp(rect.y,0,Mathf.Max(0,Screen.height/scale-rect.height));
                }
            } finally { GUI.matrix=old; GUI.skin=priorSkin; }
        }
        void Draw(int id) {
            try {
                var ed=shown.Editor;
                using(new GUILayout.HorizontalScope()) {
                    if(ActionButton("Close tools",GUILayout.Width(100))) { shown.Finishes.Cancel(); ClearAsset(); CloseStandalone(); expanded=false; throw new RefreshWindow(); }
                    if(ed && ActionButton("Export layout")) ed.Export();
                }
                int previousTab=tab;
                if(ed) tab=GUILayout.Toolbar(Mathf.Clamp(tab,0,4),new[]{"Placed","Add assets","Structure","Extract","Layout"});
                else tab=GUILayout.Toolbar(Mathf.Clamp(tab,0,2),new[]{"Structure","Assets","Site"});
                if(tab!=previousTab) { if(preview && tab!=1 && tab!=3) {epoch++;Destroy(preview);} windowScroll=Vector2.zero; picker=""; message=""; shown.Finishes.Cancel(); throw new RefreshWindow(); }
                if(ed && Event.current.type==EventType.Layout && ed.StatusVersion!=lastEditorVersion) {lastEditorVersion=ed.StatusVersion;SetMessage(ed.Status,ed.StatusKind);}
                if(message.Length>0) Feedback(message,messageKind);
                if(StandaloneOpen && bindingStatus.StartsWith("Warning")) Feedback(bindingStatus,Outcome.Warning);
                if(Event.current.type==EventType.Layout && ed && ed.Selected && selectionOwner!=ed.SelectedId) SetTarget(ed.Selected);
                using(var scroll=new GUILayout.ScrollViewScope(windowScroll)) {
                    windowScroll=scroll.scrollPosition;
                    if(ed) {
                        if(tab==0) {PickControls();Hierarchy(ed);}
                        else if(tab==1) {DrawBrowser(ed); curated=GUILayout.Toggle(curated,"Curated recipes and GUID entry");if(curated) DrawDecorations(ed);}
                        else if(tab==2) {PickControls(); DrawMaterials(); PoseControls(picked);}
                        else if(tab==3) ExtractionTab(ed);
                        else {
                            if(ActionButton("Checkpoint")) ed.Checkpoint();
                            if(ActionButton("Undo")) ed.Undo();
                            if(ActionButton("Redo")) ed.Redo();
                            if(ActionButton("Diagnose")) ed.Diagnose();
                            if(ActionButton("Retry unresolved layout rows")) ed.RetryPending();
                            foreach(var row in ed.PendingRows()) {
                                GUILayout.Label(row+" · "+ed.RowReason(row));
                                if(ActionButton("Retry this row")) ed.RetryRow(row);
                                if(discardRow==row) {
                                    if(ActionButton("Confirm discard")) {ed.DiscardRow(row);discardRow=null;}
                                    if(ActionButton("Keep row")) discardRow=null;
                                } else if(ActionButton("Discard this row…")) discardRow=row;
                            }
                            GUILayout.Label(shown.TextureStatus);
                        }
                    } else if(tab==0) { PickControls();DrawMaterials();PoseControls(picked); }
                    else if(tab==1) DrawBrowser(null);
                    else {
                        DrawArrival();
                        GUILayout.Label("Exterior offset (metres) "+(shown.Root.position-Vector3.up*shown.BuildLift-LodgePlugin.Doorstep).ToString("F2"));
                        if(ActionButton("Save exterior position and yaw")) { LodgePlugin.Instance.CommitExterior(); SetMessage("Position saved.",Outcome.Success); }
                        if(ActionButton("Export exterior snapshot")) LodgePlugin.Instance.ExportVisible();
                    }
                }
                if(Event.current.type!=EventType.Layout && Event.current.type!=EventType.Repaint && GUI.changed) rebuildGui=true;
                GUI.DragWindow(new Rect(0,0,420,20));
            } catch(RefreshWindow) {rebuildGui=true;}
            catch(Exception e) { if(e is ExitGUIException) throw; SetMessage(e.GetBaseException().Message,Outcome.Error);
                if(message!=lastGuiError) {LodgePlugin.Log.LogWarning(message+"\n"+e.StackTrace);lastGuiError=message;}
                rebuildGui=true; }
        }
        static void Feedback(string text,Outcome kind=Outcome.Info) {
            if(string.IsNullOrEmpty(text)) return;
            var style=new GUIStyle(GUI.skin.label);
            style.normal.textColor=kind==Outcome.Error || kind==Outcome.Unavailable ? new Color(1,.64f,.64f) :
                kind==Outcome.Warning ? new Color(1,.83f,.52f) : kind==Outcome.Success ? new Color(.72f,.91f,.76f) : Color.white;
            GUILayout.Label((kind==Outcome.Info ? "Status" : kind.ToString())+" · "+text,style);
        }
        void DrawDecorations(LodgeEditor ed) {
            string next=Pick("Category",category,categories);
            if(next!=null) { category=next; catalogGuid=""; }
            var labels=new List<string>();
            foreach(var a in LodgeAsset.Catalog) if(a.group==category) {
                labels.Add(a.name); if(catalogGuid=="") catalogGuid=a.guid;
            }
            var selectedRecipe=Array.Find(LodgeAsset.Catalog,delegate(LodgeAsset a){return a.guid==catalogGuid;});
            next=Pick("Recipe",selectedRecipe==null ? "Select" : selectedRecipe.name,labels);
            if(next!=null) selectedRecipe=Array.Find(LodgeAsset.Catalog,delegate(LodgeAsset a){return a.name==next;});
            if(selectedRecipe!=null) {
                catalogGuid=selectedRecipe.guid;
                if(ActionButton("Add "+selectedRecipe.name)) ed.AddDecoration(catalogGuid);
            }
            GUILayout.Label("Native decoration GUID");
            using(new GUILayout.HorizontalScope()) {
                guid=GUILayout.TextField(guid);
                if(ActionButton("Identify",GUILayout.Width(65))) ed.IdentifyDecoration(guid);
                if(ActionButton("Add GUID",GUILayout.Width(84))) ed.AddDecoration(guid);
            }
        }
        bool curated;
        public static GameObject InspectedPiece { get; private set; }
        void AdvancedInspection(GameObject obj) {
            if(!checkedInspector) {
                checkedInspector=true;
                var type=LodgeInput.OptionalExplorerType("UnityExplorer.InspectorManager");
                if(type!=null) foreach(var m in type.GetMethods(BindingFlags.Static|BindingFlags.Public)) {
                    if(m.Name!="Inspect" || m.ContainsGenericParameters) continue;
                    var p=m.GetParameters();
                    if(p.Length==0 || !p[0].ParameterType.IsAssignableFrom(typeof(GameObject))) continue;
                    bool compatible=true; for(int i=1;i<p.Length;i++) compatible &= p[i].IsOptional;
                    if(compatible) { inspect=m; break; }
                }
            }
            if(inspect==null || !ActionButton("Advanced inspection (UnityExplorer)")) return;
            InspectedPiece=obj;
            var args=new object[inspect.GetParameters().Length]; args[0]=obj;
            for(int i=1;i<args.Length;i++) args[i]=Type.Missing;
            inspect.Invoke(null,args);
        }
        string Pick(string label,string current,IEnumerable<string> options) {
            if(ActionButton(label+" · "+current)) {
                picker=picker==label ? "" : label; query=""; listScroll=Vector2.zero; throw new RefreshWindow();
            }
            if(picker!=label) return null;
            using(new GUILayout.HorizontalScope()) {
                GUILayout.Label("Search",GUILayout.Width(55)); query=GUILayout.TextField(query);
            }
            string result=null; int count=0;
            using(var scroll=new GUILayout.ScrollViewScope(listScroll,GUILayout.Height(118))) {
                listScroll=scroll.scrollPosition;
            foreach(string option in options) {
                if(option.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0) continue;
                if(ActionButton(option)) result=option;
                if(++count==60) { GUILayout.Label("Refine search for more results."); break; }
            }
            }
            if(result!=null) picker="";
            return result;
        }
        void SetUV(float[] p) {
            p=p??LodgeFinishes.Identity(); for(int i=0;i<5;i++) uv[i]=Number(p[i]);
        }
        static void Fields(string[] labels,string[] fields) {
            using(new GUILayout.HorizontalScope()) {
                for(int i=0;i<labels.Length;i++) {
                    using(new GUILayout.VerticalScope()) { GUILayout.Label(labels[i]); fields[i]=GUILayout.TextField(fields[i]); }
                }
            }
        }
        void PreviewUV(LodgeFinishes f,LodgeFinishes.Face target) {
            var values=new float[5];
            for(int i=0;i<5;i++) if(!float.TryParse(uv[i],NumberStyles.Float,CultureInfo.InvariantCulture,out values[i])) {
                SetMessage("Use decimal numbers with a period.",Outcome.Warning); return;
            }
            if(!LodgeFinishes.ValidUV(values)) { SetMessage("Use positive repeats and finite numbers.",Outcome.Warning); return; }
            f.Preview(group,target,null,true,values);
        }
        void DrawMaterials() {
            var f=shown.Finishes; f.Prune(); f.Catalogue();
            Transform assembly=picked ? picked.transform : null;
            while(assembly && assembly.parent!=shown.Root) assembly=assembly.parent;
            if(assembly && assembly.childCount>0) {
                if(ActionButton("Select assembly · "+assembly.name)) SetTarget(assembly.gameObject);
                var children=new List<string>();
                foreach(Transform child in assembly) children.Add(children.Count+" · "+child.name);
                string choice=Pick("Assembly children",picked.name,children);
                if(choice!=null) SetTarget(assembly.GetChild(children.IndexOf(choice)).gameObject);
                if(shown.Editor && shown.Editor.CanDuplicate(shown.Editor.IdOf(assembly.gameObject)) &&
                    ActionButton("Duplicate selected assembly")) shown.Editor.DuplicateDecoration(assembly.gameObject);
                if(!shown.Editor && assembly==shown.AtticAssembly && ActionButton("Save assembly pose")) { shown.SaveAssemblyPose();SetMessage("Assembly pose saved.",Outcome.Success); }
            }
            var next=Pick("Group",group,f.Groups);
            if(next!=null) { f.Cancel(); group=next; piece=""; picked=null; finish=""; SetUV(null); }
            var options=new List<string>{"Whole group"};
            foreach(var face in f.Faces) if(face.group==group) options.Add(face.id);
            next=Pick("Target",piece.Length==0 ? "Whole group" : piece,options);
            if(next!=null) { f.Cancel(); piece=next=="Whole group" ? "" : next; picked=null; finish=""; }
            var target=f.Faces.Find(delegate(LodgeFinishes.Face x){return x.id==piece;});
            if(next!=null && target!=null) SetTarget(target.r.gameObject);
            var sample=target??f.Faces.Find(delegate(LodgeFinishes.Face x){return x.group==group;});
            if(sample==null) return;
            string scope=group+"/"+piece;
            if(next!=null || uvTarget!=scope) { SetUV(f.ReadUV(sample.r)); uvTarget=scope; }
            var mat=sample.r.sharedMaterial;
            var currentUV=sample.uv??LodgeFinishes.Identity();
            GUILayout.Label("Shown on "+sample.id+" · "+(mat ? mat.name : "(loading)")+
                " · UV "+Number(currentUV[0])+" × "+Number(currentUV[1])+" · "+Number(currentUV[2])+"°");
            next=Pick("Material",finish.Length>0 ? finish : "As built",f.Materials.Keys);
            if(next!=null) { finish=next; f.Preview(group,target,finish,false,null); }
            if(finish.IndexOf("atlas",StringComparison.OrdinalIgnoreCase)>=0) GUILayout.Label("Atlas · UVs may sample unrelated regions.");
            Fields(new[]{"U","V","Degrees","Offset U","Offset V"},uv);
            using(new GUILayout.HorizontalScope()) {
                if(ActionButton("Preview UV")) PreviewUV(f,target);
                if(ActionButton("Default UV")) { SetUV(null); f.Preview(group,target,null,true,null); }
                if(ActionButton("Default finish")) { finish=""; f.Preview(group,target,"",false,null); }
            }
            using(new GUILayout.HorizontalScope()) {
                if(ActionButton("Cancel preview")) f.Cancel();
                if(ActionButton("Apply preview")) {bool applied=f.Commit(); SetMessage(applied ? f.Status : "Choose a loaded preview first.",applied ? Outcome.Success : Outcome.Warning);}
            }
            if(f.Pending) Feedback(f.Status);
            if(target!=null) {
                using(new GUILayout.HorizontalScope()) {
                    if(ActionButton("Select piece")) SetTarget(target.r.gameObject);
                    AdvancedInspection(target.r.gameObject);
                    if(ActionButton("Reset pose")) { f.Pose(target,true); message=shown.Editor ? "Pose reset. Export to keep." : "Pose reset."; }
                    if(!shown.Editor && ActionButton("Save piece pose")) { f.Pose(target,false); SetMessage("Exterior pose saved.",Outcome.Success); }
                }
            }
        }
        void DrawArrival() {
            var plugin=LodgePlugin.Instance;
            showArrival=GUILayout.Toggle(showArrival,"Edit exterior arrival");
            markerValid=false; if(!showArrival) return;
            GUILayout.Label("Local offset from doorstep (metres)");
            Fields(new[]{"Right (X)","Up (Y)","Inward (Z)"},offset);
            Vector3 delta;
            try { delta=new Vector3(ReadNumber(offset[0]),ReadNumber(offset[1]),ReadNumber(offset[2])); }
            catch(FormatException) { GUILayout.Label("Enter three decimal numbers."); return; }
            var world=plugin.ExteriorBase+LodgePlugin.Inward*delta;
            marker=world; markerValid=LayoutFile.Finite(world.x,world.y,world.z);
            GUILayout.Label("Proposed world point "+world.ToString("F3"));
            if(ActionButton("Validate and save arrival")) message=plugin.SaveArrival(delta);
            if(ActionButton("Reset arrival to doorstep")) {
                message=plugin.ResetArrival(); offset=new[]{"0","0","0"};
            }
        }
    }
}
