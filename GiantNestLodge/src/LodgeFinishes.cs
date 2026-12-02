using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Newtonsoft.Json;
using UnityEngine;

namespace GiantNestLodge {
    // A Face owns a generated mesh. Native meshes and materials are never written to.
    public sealed class LodgeFinishes : MonoBehaviour {
        internal const float TileMetres=2f;
        internal sealed class Face {
            internal string id,group;
            internal Renderer r;
            internal Mesh mesh;
            internal Material authored;
            internal Vector2[] basis,authoredUV;
            internal Vector4[] nativeTangents;
            internal float[] uv;
            internal Vector3 pos,scale;
            internal Quaternion rot;
            internal Transform parent;
            internal ConfigEntry<string> entry;
            internal ExteriorEdit saved;
            internal int ticket;
        }
        internal sealed class ExteriorEdit {
            public string material;
            public float[] uv,pose;
        }
        readonly Dictionary<Renderer,Face> byRenderer=new Dictionary<Renderer,Face>();
        internal readonly List<Face> Faces=new List<Face>();
        internal SortedDictionary<string,string> Materials;
        internal readonly List<string> Groups=new List<string>();
        readonly Dictionary<Face,Material> previous=new Dictionary<Face,Material>();
        readonly Dictionary<Face,float[]> previousUv=new Dictionary<Face,float[]>();
        readonly Dictionary<string,ExteriorEdit> legacy=new Dictionary<string,ExteriorEdit>();
        internal bool Pending { get { return previous.Count>0; } }
        int previewTicket;
        bool ready,changeUV;
        string chosen,previewGroup; Face previewFace; float[] proposed;
        internal string Status="";
        LodgeBuilder site; NativeArt art;
        internal void Initialize(LodgeBuilder b,NativeArt a) {
            site=b; art=a;
            if(b.Editor) return;
            var names=new[]{"","Mat_HoS_WoodenWall","Mat_HoS_WoodenFloor","Mat_Arch_Forlorn_Pillar_Wooden_01_A","Mat_WoodenBeams_01"};
            foreach(string g in new[]{"Walls","Frame","Door","Shutters"}) {
                var cfg=LodgePlugin.Instance.Config.Bind("Exterior finishes",g,"0,1","Legacy 0.8.0 group finish.");
                var pair=cfg.Value.Split(','); int m,d;
                if(pair.Length==2 && int.TryParse(pair[0],out m) && int.TryParse(pair[1],out d) && m>=0 && m<names.Length && d>=0 && d<3)
                    legacy[g]=new ExteriorEdit{material=names[m],uv=new[]{new[]{.5f,1f,2f}[d],new[]{.5f,1f,2f}[d],0,0,0}};
            }
        }
        internal void Catalogue() { if(Materials==null) Materials=art.ArchitecturalMaterials(); }
        internal Mesh MapCube(GameObject g,float width,float height,float depth,bool timber) {
            var filter=g.GetComponent<MeshFilter>();
            var mesh=Instantiate(filter.sharedMesh); mesh.name=g.name+" mapped";
            mesh.uv=PhysicalUV(mesh,g.transform.localPosition,width,height,depth,timber);
            mesh.RecalculateTangents(); filter.sharedMesh=mesh; return mesh;
        }
        static Vector2[] PhysicalUV(Mesh mesh,Vector3 origin,float width,float height,float depth,bool timber) {
            var points=mesh.vertices; var normals=mesh.normals; var uv=new Vector2[points.Length];
            var size=new Vector3(width,height,depth);
            for(int i=0;i<points.Length;i++) {
                var p=Vector3.Scale(points[i],size)+origin;
                var n=normals[i];
                bool faceX=Mathf.Abs(n.x)>.5f,faceY=Mathf.Abs(n.y)>.5f;
                float u=faceX ? p.z : p.x, v=faceY ? p.z : p.y;
                if(timber && width>height && width>=depth && !faceX) { u=faceY ? p.z : p.y; v=p.x; }
                if(timber && depth>height && depth>width && (faceX || faceY)) { u=faceY ? p.x : p.y; v=p.z; }
                uv[i]=new Vector2(u,v)/TileMetres;
            }
            return uv;
        }
        internal static bool Structural(string name) { return GroupOf(name)!=null; }
        static string GroupOf(string n) {
            switch(n) {
                case "Oak door": return "Door";
                case "Shutter board": return "Shutters";
                case "Boarded gable": return "Gables";
                case "Wall bay": case "Above window": case "Under window": case "Front wall": case "Rear wall": case "Lintel": return "Walls";
                case "Upright": return "Posts";
                case "Wall plate": case "Wall rail": return "Beams and rails";
                case "Carved jamb": case "Door head": return "Door frame";
                case "Casement": case "Window sill": return "Window frames";
                case "Shutter strap": return "Window straps";
                case "Hinge strap": return "Door braces";
                case "Window": case "East glazing": case "West glazing": return "Glazing";
                case "TopTrim": case "BottomTrim": case "LeftTrim": case "RightTrim": return "Attic window casing";
                case "Theud ring handle": case "Door knocker": return "Door hardware";
                case "Raftered roof": return "Roof";
                case "Ground floor": case "Attic floor": return n;
                case "Threshold stone": case "Sill": return "Threshold";
                case "Stone footing": return "Foundation";
                case "Stair stringer": case "Open stair tread": return "Stairs";
                default: return null;
            }
        }
        Collider stairRamp;
        readonly List<Face> treads=new List<Face>();
        bool independentTreads;
        void LateUpdate() {
            if(!stairRamp) return;
            bool changed=false;
            foreach(var f in treads) {
                if(!f.r || !f.r.gameObject.activeInHierarchy) { changed=true; break; }
                var t=f.r.transform;
                if(t.parent!=transform || (t.localPosition-f.pos).sqrMagnitude>1e-8f ||
                    Quaternion.Angle(t.localRotation,f.rot)>.015f || (t.localScale-f.scale).sqrMagnitude>1e-8f) { changed=true; break; }
            }
            if(changed==independentTreads) return;
            independentTreads=changed; stairRamp.enabled=!changed;
            foreach(var f in treads) if(f.r) f.r.GetComponent<Collider>().enabled=changed;
            Physics.SyncTransforms();
        }
        static string LegacyGroup(string group) {
            switch(group) {
                case "Gables": return "Walls";
                case "Beams and rails": case "Window frames": case "Posts": case "Door frame": return "Frame";
                default:return group;
            }
        }
        internal void Seal() {
            var ramp=transform.Find("Stair walking surface");
            if(ramp) stairRamp=ramp.GetComponent<Collider>();
            var counts=new Dictionary<string,int>();
            foreach(var r in GetComponentsInChildren<MeshRenderer>(true)) {
                string group=GroupOf(r.name);
                if(group==null) continue;
                var t=r.transform;
                var mesh=r.GetComponent<MeshFilter>().sharedMesh;
                int ordinal; counts.TryGetValue(r.name,out ordinal); counts[r.name]=ordinal+1;
                var f=new Face{id=r.name+"."+ordinal,group=group,r=r,mesh=mesh,basis=mesh && mesh.isReadable ? mesh.uv : null,
                    authored=r.enabled ? r.sharedMaterial : null,pos=t.localPosition,rot=t.localRotation,scale=t.localScale,parent=t.parent};
                if(!site.Editor && r.name=="Stone footing") {
                    f.basis=PhysicalUV(mesh,t.localPosition,t.localScale.x,t.localScale.y,t.localScale.z,false);
                    mesh.uv=f.basis; mesh.RecalculateTangents();
                }
                f.authoredUV=f.basis;
                if(mesh && mesh.isReadable && (group=="Glazing" || group=="Door hardware")) f.nativeTangents=mesh.tangents;
                if(site.Editor && mesh && mesh.vertexCount==24 && r.name!="Raftered roof" && group!="Attic window casing") {
                    bool timber=group=="Beams and rails" || group=="Posts" || group=="Window frames" || group=="Door frame" || group=="Door braces";
                    f.basis=PhysicalUV(mesh,t.localPosition,t.localScale.x,t.localScale.y,t.localScale.z,timber);
                }
                if(site.Editor && r.name=="Boarded gable" && mesh) {
                    var points=mesh.vertices; f.basis=new Vector2[points.Length];
                    for(int i=0;i<points.Length;i++) f.basis[i]=new Vector2(points[i].x,points[i].y)/TileMetres;
                }
                if(!Groups.Contains(group)) Groups.Add(group);
                Faces.Add(f); byRenderer.Add(r,f);
                if(r.name=="Open stair tread") treads.Add(f);
                if(!site.Editor) {
                    f.entry=LodgePlugin.Instance.Config.Bind("Exterior pieces",f.id,"","Local architectural override.");
                    if(f.entry.Value.Length!=0) {
                        try {
                            f.saved=JsonConvert.DeserializeObject<ExteriorEdit>(f.entry.Value);
                            if(f.saved==null || !ValidUV(f.saved.uv) || !ValidPose(f.saved.pose)) throw new InvalidDataException();
                            if(f.saved.pose!=null) SetPose(t,f.saved.pose);
                        } catch(Exception) { f.saved=null; LodgePlugin.Log.LogWarning("Invalid exterior override retained for "+f.id); }
                    }
                    LoadExterior(f);
                }
            }
            Groups.Sort(StringComparer.Ordinal);
            Physics.SyncTransforms();
        }
        internal void AuthoredPosition(Renderer r,Vector3 position) {
            Face f; if(!byRenderer.TryGetValue(r,out f)) return;
            f.pos=position; if(f.saved==null || f.saved.pose==null) r.transform.localPosition=position;
        }
        internal void Authored(Renderer r,Material mat) {
            Face f; if(!byRenderer.TryGetValue(r,out f)) return;
            f.authored=mat;
            if(!f.mesh) { f.mesh=r.GetComponent<MeshFilter>().sharedMesh; if(f.mesh && f.mesh.isReadable) f.authoredUV=f.basis=f.mesh.uv; }
            if(f.mesh && (f.group=="Glazing" || f.group=="Door hardware") && f.mesh.isReadable)
                f.nativeTangents=f.mesh.tangents;
            if(!site.Editor) LoadExterior(f); else if(f.uv!=null) SetUV(f,f.uv);
        }
        void LoadExterior(Face f) {
            ExteriorEdit old; legacy.TryGetValue(LegacyGroup(f.group),out old);
            var saved=f.saved;
            var name=saved!=null && saved.material!=null ? saved.material : old!=null ? old.material : "";
            var uv=saved!=null && saved.uv!=null ? saved.uv : old!=null ? old.uv : null;
            SetUV(f,uv);
            int ticket=++f.ticket;
            if(string.IsNullOrEmpty(name)) { if(f.authored) f.r.sharedMaterial=f.authored; return; }
            Catalogue();
            Load(name,delegate(Material m){if(!this || !f.r || ticket!=f.ticket) return;
                if(previous.ContainsKey(f)) {
                    previous[f]=m;
                    if(chosen==null) f.r.sharedMaterial=m;
                } else f.r.sharedMaterial=m;});
        }
        void Load(string name,Action<Material> use) {
            string key;
            if(!Materials.TryGetValue(name,out key)) key=name;
            art.Get<Material>(key,name,use,delegate(string why){Status=why;});
        }
        internal static bool ValidPose(float[] p) {
            return p==null || (p.Length==10 && LayoutFile.Finite(p) &&
                Mathf.Abs(p[3]*p[3]+p[4]*p[4]+p[5]*p[5]+p[6]*p[6]-1)<.01f &&
                p[7]>0 && p[8]>0 && p[9]>0);
        }
        internal static void SetPose(Transform t,float[] p) {
            t.localPosition=new Vector3(p[0],p[1],p[2]);
            t.localRotation=new Quaternion(p[3],p[4],p[5],p[6]);
            t.localScale=new Vector3(p[7],p[8],p[9]);
        }
        internal void Refit(Renderer r) {
            Face f; if(!byRenderer.TryGetValue(r,out f)) return;
            var t=r.transform;
            f.pos=t.localPosition; f.scale=t.localScale;
            f.authoredUV=f.basis=PhysicalUV(f.mesh,t.localPosition,t.localScale.x,t.localScale.y,t.localScale.z,false);
            SetUV(f,f.uv);
            if(f.saved!=null && f.saved.pose!=null) SetPose(t,f.saved.pose);
        }
        internal void Pose(Face f,bool reset) {
            if(f==null) throw new ArgumentException("Choose an individual piece.");
            var t=f.r.transform;
            if(reset) {
                if(site.Editor) site.Editor.Checkpoint();
                if(t.parent!=f.parent) t.SetParent(f.parent,false);
                t.localPosition=f.pos; t.localRotation=f.rot; t.localScale=f.scale;
            }
            if(!site.Editor) {
                if(t.parent!=f.parent) throw new InvalidOperationException("Restore the authored parent before saving an exterior pose.");
                var p=t.localPosition; var q=t.localRotation; var s=t.localScale;
                var pose=new[]{p.x,p.y,p.z,q.x,q.y,q.z,q.w,s.x,s.y,s.z};
                if(!ValidPose(pose)) throw new ArgumentException("Pose requires finite coordinates and positive scale.");
                if(f.saved==null) f.saved=new ExteriorEdit();
                f.saved.pose=reset ? null : pose; Save(f);
            }
            Physics.SyncTransforms();
        }
        internal void CaptureExteriorPoses() {
            if(site.Editor) return;
            var edits=new List<Face>();
            foreach(var f in Faces) {
                if(!f.r || f.entry==null) continue;
                var t=f.r.transform;
                if(t.parent!=f.parent) throw new InvalidOperationException("Restore the exterior parent of "+f.id+" before export.");
                var p=t.localPosition; var q=t.localRotation; var s=t.localScale;
                var pose=new[]{p.x,p.y,p.z,q.x,q.y,q.z,q.w,s.x,s.y,s.z};
                if(!ValidPose(pose)) throw new InvalidOperationException("Invalid pose on "+f.id);
                if(f.saved!=null && f.saved.pose!=null) {
                    if(!System.Linq.Enumerable.SequenceEqual(pose,f.saved.pose)) edits.Add(f);
                } else if((p-f.pos).sqrMagnitude>1e-8f || Quaternion.Angle(q,f.rot)>.015f || (s-f.scale).sqrMagnitude>1e-8f)
                    edits.Add(f);
            }
            var config=LodgePlugin.Instance.Config; bool auto=config.SaveOnConfigSet;
            try { config.SaveOnConfigSet=false; foreach(var f in edits) Pose(f,false); }
            finally { config.SaveOnConfigSet=auto; }
        }
        static void Save(Face f) { f.entry.Value=JsonConvert.SerializeObject(f.saved); }
        internal static bool ValidUV(float[] p) {
            return p==null || (p.Length==5 && LayoutFile.Finite(p) && p[0]>0 && p[1]>0);
        }
        internal static float[] Identity() { return new[]{1f,1f,0f,0f,0f}; }
        static void SetUV(Face f,float[] values) {
            if(!ValidUV(values)) throw new ArgumentException("UV needs positive U/V repeats and finite rotation/offsets.");
            f.uv=values;
            if(!f.mesh || f.basis==null) return;
            var uv=(Vector2[])(values==null ? f.authoredUV : f.basis).Clone();
            if(values!=null) {
                float a=values[2]*Mathf.Deg2Rad, c=Mathf.Cos(a),s=Mathf.Sin(a);
                for(int i=0;i<uv.Length;i++) {
                    float x=uv[i].x*values[0],y=uv[i].y*values[1];
                    uv[i]=new Vector2(c*x-s*y+values[3],s*x+c*y+values[4]);
                }
            }
            f.mesh.uv=uv;
            if(values==null && f.nativeTangents!=null) f.mesh.tangents=f.nativeTangents;
            else f.mesh.RecalculateTangents();
        }
        internal void RegisterAddition(GameObject obj,Material authored,Mesh mesh) {
            var r=obj.GetComponent<Renderer>(); var t=obj.transform;
            var id="";
            var face=new Face{id=id,group="Placed mesh surfaces",r=r,mesh=mesh,authored=authored,pos=t.localPosition,
                rot=t.localRotation,scale=t.localScale,parent=t.parent,basis=mesh.isReadable ? mesh.uv : null};
            face.authoredUV=face.basis;
            byRenderer[r]=face;
        }
        internal void ExposeAddition(Renderer r,string id) {
            Face face; if(!byRenderer.TryGetValue(r,out face) || Faces.Contains(face)) return;
            face.id=id; Faces.Add(face); if(!Groups.Contains(face.group)) Groups.Add(face.group);
        }
        internal void Prune() {
            Faces.RemoveAll(delegate(Face f){if(f.r) return false; byRenderer.Remove(f.r); previous.Remove(f); previousUv.Remove(f); return true;});
        }
        internal float[] ReadUV(Renderer r) {
            Face f; if(!r || !byRenderer.TryGetValue(r,out f)) return null;
            return previousUv.ContainsKey(f) ? previousUv[f] : f.uv;
        }
        internal void RestoreUV(Renderer r,float[] p) {
            Face f;
            if(!r || !byRenderer.TryGetValue(r,out f)) throw new InvalidDataException("Missing architectural renderer");
            SetUV(f,p);
        }
        internal Material[] ForSnapshot(Renderer r) {
            Face f; Material m;
            if(byRenderer.TryGetValue(r,out f) && previous.TryGetValue(f,out m)) return new[]{m};
            return r.sharedMaterials;
        }
        internal void Preview(string group,Face only,string material,bool updateUV,float[] mapping) {
            if(Pending && previewGroup==group && previewFace==only) {
                if(material==null) material=chosen;
                if(!updateUV && changeUV) { updateUV=true; mapping=proposed; }
            }
            Cancel(); Catalogue(); previewGroup=group; previewFace=only;
            if(!ValidUV(mapping)) throw new ArgumentException("Invalid UV values");
            foreach(var f in Faces) if(f.group==group && (only==null || f==only)) {
                if(updateUV && f.mesh && !f.mesh.isReadable) { Cancel(); throw new InvalidOperationException("Native hardware UV data is not CPU-readable."); }
                if(!f.authored || !f.mesh) { Cancel(); throw new InvalidOperationException("Piece assets are still loading."); }
                previous.Add(f,f.r.sharedMaterial); previousUv.Add(f,f.uv);
            }
            if(previous.Count==0) return;
            chosen=material; changeUV=updateUV; proposed=mapping;
            int ticket=++previewTicket;
            Action<Material> apply=delegate(Material m) {
                if(!this || ticket!=previewTicket) return;
                foreach(var f in previous.Keys) {
                    if(material!=null) f.r.sharedMaterial=m ? m : f.authored;
                    if(updateUV) SetUV(f,mapping);
                }
                ready=true; Status="Preview ready.";
            };
            Status="Loading preview...";
            if(string.IsNullOrEmpty(material)) apply(null); else Load(material,apply);
        }
        internal void Cancel() {
            previewTicket++; ready=false;
            foreach(var item in previous) {
                item.Key.r.sharedMaterial=item.Value; SetUV(item.Key,previousUv[item.Key]);
            }
            previous.Clear(); previousUv.Clear();
        }
        internal bool Commit() {
            if(!Pending || !ready) return false;
            if(site.Editor) site.Editor.Checkpoint();
            else {
                var config=LodgePlugin.Instance.Config; bool auto=config.SaveOnConfigSet;
                try {
                    config.SaveOnConfigSet=false;
                    foreach(var f in previous.Keys) {
                        if(f.saved==null) f.saved=new ExteriorEdit();
                        if(chosen!=null) { f.ticket++; f.saved.material=chosen; }
                        if(changeUV) f.saved.uv=proposed??Identity();
                        Save(f);
                    }
                    config.Save();
                } finally { config.SaveOnConfigSet=auto; }
            }
            previous.Clear(); previousUv.Clear(); previewTicket++; ready=false;
            Status=site.Editor ? "Applied. Export layout to keep the edit." : "Exterior edit saved.";
            return true;
        }
    }
}
