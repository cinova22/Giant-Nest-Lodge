using System;
using System.Collections.Generic;
using UnityEngine;

namespace GiantNestLodge {
    internal sealed partial class LodgeBuilder {
        internal readonly NativeModels Models=new NativeModels();
        internal Transform AtticAssembly;
        readonly List<GameObject> winterShutters=new List<GameObject>();
        readonly List<MeshRenderer> glazing=new List<MeshRenderer>(), casing=new List<MeshRenderer>();
        MeshRenderer ring;
        bool disposed;
        const string Glass="Mat_Arch_Cuanacht_Window_01 1",Rust="Atlas_Metal_Rusty_02_Lit";
        Transform Part(Transform parent,string name,Vector3 p,Vector3 s,float yaw) {
            var t=new GameObject(name).transform; t.SetParent(parent,false);
            t.localPosition=p; t.localRotation=Quaternion.Euler(0,yaw,0); t.localScale=s; return t;
        }
        MeshRenderer Surface(Transform t) {
            t.gameObject.AddComponent<MeshFilter>();
            var r=t.gameObject.AddComponent<MeshRenderer>(); r.enabled=false; return r;
        }
        BepInEx.Configuration.ConfigEntry<string> assemblyEntry;
        internal void SaveAssemblyPose() {
            if(assemblyEntry==null || AtticAssembly.parent!=Root) throw new InvalidOperationException("Select the exterior attic assembly under its original parent.");
            var t=AtticAssembly; var p=t.localPosition; var q=t.localRotation; var s=t.localScale;
            var pose=new[]{p.x,p.y,p.z,q.x,q.y,q.z,q.w,s.x,s.y,s.z};
            if(!LodgeFinishes.ValidPose(pose)) throw new InvalidOperationException("Invalid exterior assembly pose.");
            assemblyEntry.Value=Newtonsoft.Json.JsonConvert.SerializeObject(pose);
        }
        void NativeOpenings(bool outside) {
            ring=Surface(Part(Root,"Theud ring handle",outside ? new Vector3(.416138f,.954804f,1.204434f) :
                new Vector3(.518616f,1.254822f,.132080f),Vector3.one*.7f,outside ? 180 : 0));
            if(outside) foreach(int sign in new[]{1,-1})
                glazing.Add(Surface(Part(Root,sign>0 ? "East glazing" : "West glazing",new Vector3(sign*2.8014f,1.5754f,3.9231f),
                    new Vector3(.8278f,.49f,.5f),sign>0 ? 90 : 270)));
            else {
                // Retain retired IDs so legacy layout rows can still be resolved.
                foreach(string side in new[]{"West glazing","East glazing"}) {
                    bool west=side=="West glazing";
                    var old=Surface(Part(Root,side,new Vector3(west ? -3.9387f : 3.9387f,1.5429f,west ? 3.485f : 3.515f),
                        new Vector3(.81f,.51f,.5f),west ? 90 : 270));
                    old.gameObject.SetActive(false);glazing.Add(old);
                }
            }
            AtticAssembly=Part(Root,outside ? "Attic Window Exterior" : "Attic Window Interior",
                outside ? new Vector3(0,6.079681f,1.259952f) : new Vector3(.008240f,6.116943f,.080078f),Vector3.one,outside ? 180 : 0);
            if(outside) {
                assemblyEntry=LodgePlugin.Instance.Config.Bind("Exterior assemblies","AtticWindow","","Exterior attic window local pose.");
                if(assemblyEntry.Value.Length>0) try {
                    var pose=Newtonsoft.Json.JsonConvert.DeserializeObject<float[]>(assemblyEntry.Value);
                    if(pose==null || !LodgeFinishes.ValidPose(pose)) throw new FormatException();
                    LodgeFinishes.SetPose(AtticAssembly,pose);
                } catch(Exception){ LodgePlugin.Log.LogWarning("Invalid attic window pose retained in configuration."); }
            }
            WindowCasing(AtticAssembly);
            glazing.Add(Surface(Part(AtticAssembly,"Window",new Vector3(0,-1.0791f,0),new Vector3(.8278f,outside ? .49f : .5451f,.5f),0)));
            if(!outside) foreach(int side in new[]{-1,1}) {
                var assembly=Part(Root,side<0 ? "Ground Window West" : "Ground Window East",
                    new Vector3(side*3.899994f,2.5f,3.5f),new Vector3(.9103141f,.8352172f,1),side<0 ? 90 : 270);
                WindowCasing(assembly);
                glazing.Add(Surface(Part(assembly,"Window",new Vector3(1.11127143e-7f,-1.09913087f,-.0587643534f),
                    new Vector3(.932202041f,.5671542f,.5f),0)));
            }
        }
        void WindowCasing(Transform assembly) {
            foreach(string name in new[]{"TopTrim","BottomTrim","LeftTrim","RightTrim"}) {
                bool rail=name=="TopTrim" || name=="BottomTrim";
                var t=GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                t.name=name; t.SetParent(assembly,false);
                var collider=t.GetComponent<Collider>(); collider.enabled=false; UnityEngine.Object.Destroy(collider);
                t.localPosition=new Vector3(rail ? 0 : name=="LeftTrim" ? -.650024f : .650024f,
                    rail ? (name=="TopTrim" ? -.085f : -1.184131f) : -.634565f,0);
                var s=rail ? new Vector3(1.450049f,.17f,.10f) : new Vector3(.15f,.929131f,.10f);
                t.localScale=s; generated.Add(Finishes.MapCube(t.gameObject,s.x,s.y,s.z,true));
                var r=t.GetComponent<MeshRenderer>(); r.enabled=false; casing.Add(r);
            }

        }
        void LoadOpenings(bool outside) {
            LoadRecipe(false,delegate(Mesh mesh) {
                generated.Add(mesh);
                art.Get<Material>("6ff067a458ee0554c972dc68cbdedb87",Rust,delegate(Material m){ InstallSurface(ring,mesh,m); });
            });
            LoadRecipe(true,delegate(Mesh master) {
                generated.Add(master);
                art.Get<Material>("4f4802557b027ba4eb4a5d9874eb3eb5",Glass,delegate(Material glass) {
                    if(disposed) return;
                    foreach(var r in glazing) {
                        if(outside && r.name=="Window") {
                            var p=new Vector3(0,-.19f-master.bounds.max.y*.49f,0);
                            Finishes.AuthoredPosition(r,p);
                        }
                        var copy=UnityEngine.Object.Instantiate(master); generated.Add(copy); InstallSurface(r,copy,glass);
                    }
                    foreach(var shutter in winterShutters) {
                        if(Editor) Editor.AuthoredInactive(shutter); else shutter.SetActive(false);
                    }
                    art.Get<Material>(Floor[0],Floor[1],delegate(Material wood) {
                        foreach(var r in casing) InstallSurface(r,r.GetComponent<MeshFilter>().sharedMesh,wood);
                    });
                });
            });
        }
        void InstallSurface(MeshRenderer r,Mesh mesh,Material material) {
            if(disposed || !r) return;
            r.GetComponent<MeshFilter>().sharedMesh=mesh;
            r.sharedMaterial=material; r.enabled=true;
            Finishes.Authored(r,material); if(Editor) Editor.AuthoredMaterial(r);
        }
        void LoadRecipe(bool window,Action<Mesh> use) {
            string name=window ? NativeGeometry.WindowName : NativeGeometry.DoorName;
            Action<Mesh> read=delegate(Mesh m) {
                NativeGeometry.Read(m,delegate(NativeGeometry g) {
                    if(disposed) return;
                    var result=g.Approved(window);
                    LodgePlugin.Log.LogInfo(Scene.name+" reconstructed "+result.name+" from "+m.name+" · "+result.vertexCount+" vertices · index hash "+g.hash.ToString("X8"));
                    use(result);
                },delegate(string why){if(!disposed) LodgePlugin.Log.LogWarning(name+" recipe unavailable: "+why);});
            };
            Action<string> missing=delegate(string why){LodgePlugin.Log.LogWarning(why);};
            if(window) Models.Mesh(NativeGeometry.WindowGuid,name,1108,1,read,delegate(string why) {
                LodgePlugin.Log.LogInfo(why+" Trying the other catalogued Cuanacht model with the same strict signature.");
                Models.Mesh("a6c2b62c51b79c94e874ac92e88aa657",name,1108,1,read,missing,true);
            });
            else Models.Mesh(NativeGeometry.DoorGuid,name,1803,-1,read,missing,true);
        }
    }
}
