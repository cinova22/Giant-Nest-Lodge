using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using System.Collections;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace GiantNestLodge {
    [Serializable] internal sealed class LayoutFile {
        public int schema=1;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public int groundWindowDefaults;
        public string scene=LodgeScene.Name;
        public List<LayoutNode> nodes=new List<LayoutNode>();
        internal void Validate() {
            if(schema!=1 || groundWindowDefaults<0 || groundWindowDefaults>1 || scene!=LodgeScene.Name || nodes==null) throw new InvalidDataException("Wrong lodge layout format.");
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var n in nodes) {
                if(n==null || string.IsNullOrEmpty(n.id) || !ids.Add(n.id) || n.changes<0 || (n.changes&~1023)!=0)
                    throw new InvalidDataException("Invalid or duplicate layout row.");
                if((n.changes&LayoutNode.Collision)!=0 && !n.solid.HasValue) throw new InvalidDataException("Missing collision setting on "+n.id);
                if((n.changes&LayoutNode.Mapping)!=0 && (n.uv==null || !LodgeFinishes.ValidUV(n.uv))) throw new InvalidDataException("Invalid architectural UV on "+n.id);
                if(n.wick && (!n.added || n.asset!=LodgeEditor.Candle)) throw new InvalidDataException("Unexpected candle recipe on "+n.id);
                if(n.added && (!MeshDesign.IsKey(n.asset) || !n.id.StartsWith("add/",StringComparison.Ordinal) ||
                    !LodgeEditor.IsGuid(n.id.Substring(4)))) throw new InvalidDataException("Invalid decoration recipe "+n.id);
                if(!Finite(n.pos.x,n.pos.y,n.pos.z,n.rot.x,n.rot.y,n.rot.z,n.rot.w,n.scale.x,n.scale.y,n.scale.z) ||
                    ((n.changes&LayoutNode.Pose)!=0 && Mathf.Abs(Quaternion.Dot(n.rot,n.rot)-1f)>.01f))
                    throw new InvalidDataException("Invalid transform on "+n.id);
                if((n.changes&LayoutNode.Lighting)!=0 && (n.light==null || !n.light.Valid()))
                    throw new InvalidDataException("Invalid light on "+n.id);
                if((n.changes&LayoutNode.Drake)!=0 && (n.drake==null || n.drake.Length==0)) throw new InvalidDataException("Missing Drake material slots on "+n.id);
                if((n.changes&LayoutNode.Materials)!=0 && n.materials==null) throw new InvalidDataException("Missing material slots on "+n.id);
            }
            var parents=new Dictionary<string,string>();
            foreach(var n in nodes) if((n.changes&LayoutNode.Parent)!=0) parents.Add(n.id,n.parent);
            foreach(var id in parents.Keys) {
                var seen=new HashSet<string>(); string p=id;
                while(p!=null && parents.TryGetValue(p,out p)) if(!seen.Add(p??"")) throw new InvalidDataException("Parent cycle at "+id);
            }
        }
        internal static bool Finite(params float[] values) {
            foreach(float x in values) if(float.IsNaN(x)||float.IsInfinity(x)) return false;
            return true;
        }
    }
    [Serializable] internal sealed class LayoutNode {
        internal const int Pose=1, Size=2, Active=4, Materials=8, Lighting=16, Parent=32, Removed=64, Drake=128, Mapping=256, Collision=512;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public bool? solid;
        public string id,asset,parent;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string groupName;
        public int changes;
        public bool added,active;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool wick;
        public Vector3 pos,scale;
        public Quaternion rot;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public float[] uv;
        public string[] materials,drake;
        public Lamp light;
        internal LayoutNode WithoutMaterials() {
            var rest=(LayoutNode)MemberwiseClone();rest.changes&=~Materials;return rest;
        }
        // Pending fields retain their serialized value. A successful edit of another
        // field on this same piece must survive alongside the pending override.
        internal LayoutNode WithLiveFields(LayoutNode live) {
            int flags=live.changes & ~changes;
            if(flags==0) return this;
            var copy=(LayoutNode)MemberwiseClone();
            if((flags&(Pose|Parent))!=0) {
                // A pose and its coordinate space are inseparable.
                if(parent==live.parent || (changes&(Parent|Pose))==0) {
                    copy.parent=live.parent;copy.pos=live.pos;copy.rot=live.rot;
                } else flags&=~(Pose|Parent);
            }
            if((flags&Size)!=0) copy.scale=live.scale;
            if((flags&(Active|Removed))!=0) {
                if((changes&(Active|Removed))==0) copy.active=live.active;
                else flags&=~(Active|Removed);
            }
            if((flags&Materials)!=0) copy.materials=live.materials;
            if((flags&Lighting)!=0) copy.light=live.light;
            if((flags&Drake)!=0) copy.drake=live.drake;
            if((flags&Mapping)!=0) copy.uv=live.uv;
            if((flags&Collision)!=0) copy.solid=live.solid;
            copy.changes|=flags;
            return copy;
        }
        internal int Difference(LayoutNode other) {
            int mask=0;
            if(solid.HasValue && solid!=other.solid) mask|=Collision;
            if(uv!=other.uv && (uv==null || other.uv==null || !System.Linq.Enumerable.SequenceEqual(uv,other.uv))) mask|=Mapping;
            if((pos-other.pos).sqrMagnitude>0.00000004f || Quaternion.Angle(rot,other.rot)>.015f) mask|=Pose;
            if((scale-other.scale).sqrMagnitude>0.0000000001f) mask|=Size;
            if(active!=other.active) mask|=Active;
            if(parent!=other.parent) mask|=Parent|Pose|Size;
            if(materials!=null && !Same(materials,other.materials)) mask|=Materials;
            if(drake!=null && other.drake!=null && !Same(drake,other.drake)) mask|=Drake;
            if(light!=null && !light.Same(other.light)) mask|=Lighting;
            return mask;
        }
        static bool Same(string[] a,string[] b) {
            if(b==null || a.Length!=b.Length) return false;
            for(int i=0;i<a.Length;i++) if(a[i]!=b[i]) return false;
            return true;
        }
    }
    [Serializable] internal sealed class Lamp {
        public bool enabled;
        public Color color;
        public float intensity,range,spotAngle;
        public int type,shadows;
        [JsonConstructor] internal Lamp() {}
        internal Lamp(Light l) {
            enabled=l.enabled; color=l.color; intensity=l.intensity; range=l.range;
            spotAngle=l.spotAngle; type=(int)l.type; shadows=(int)l.shadows;
        }
        internal bool Valid() {
            return LayoutFile.Finite(color.r,color.g,color.b,color.a,intensity,range,spotAngle) &&
                Enum.IsDefined(typeof(LightType),type) && Enum.IsDefined(typeof(LightShadows),shadows);
        }
        internal bool Same(Lamp v) {
            return v!=null && enabled==v.enabled && color==v.color && Mathf.Approximately(intensity,v.intensity) &&
                Mathf.Approximately(range,v.range) && Mathf.Approximately(spotAngle,v.spotAngle) && type==v.type && shadows==v.shadows;
        }
        internal void Apply(Light l) {
            l.type=(LightType)type; l.shadows=(LightShadows)shadows; l.color=color;
            l.range=range; l.spotAngle=spotAngle; l.intensity=intensity; l.enabled=enabled;
        }
    }
    internal static class LayoutStore {
        internal static readonly string DirectoryPath=Path.Combine(BepInEx.Paths.ConfigPath,"GiantNestLodge");
        internal static string Active { get { return Path.Combine(DirectoryPath,"active.json"); } }
        internal static string Stamp() { return DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6); }
        internal static string FromName(string name) {
            if(string.IsNullOrEmpty(name) || Path.GetFileName(name)!=name ||
                !name.EndsWith(".json",StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use a JSON filename in "+DirectoryPath);
            return Path.Combine(DirectoryPath,name);
        }
        // Limit Unity value types to their stored components. Their public computed
        // properties (e.g. normalized, eulerAngles, linear) are not layout data.
        sealed class Fields : DefaultContractResolver {
            protected override List<MemberInfo> GetSerializableMembers(Type type) {
                if(type==typeof(LayoutFile) || type==typeof(LayoutNode) || type==typeof(Lamp) ||
                    type==typeof(Vector3) || type==typeof(Quaternion) || type==typeof(Color))
                    return new List<MemberInfo>(type.GetFields(BindingFlags.Instance|BindingFlags.Public));
                return base.GetSerializableMembers(type);
            }
        }
        static readonly JsonSerializerSettings Settings=new JsonSerializerSettings {
            ContractResolver=new Fields(), DateParseHandling=DateParseHandling.None,
            TypeNameHandling=TypeNameHandling.None, Culture=System.Globalization.CultureInfo.InvariantCulture
        };
        internal sealed class MissingNodes : IOException {
            internal MissingNodes() : base("0.7.0 layout header contains no nodes array.") {}
        }
        static LayoutFile Decode(string json) {
            var doc=JsonConvert.DeserializeObject<JObject>(json,Settings);
            if(doc==null || doc["schema"]==null || doc["schema"].Type!=JTokenType.Integer ||
                (int)doc["schema"]!=1 || (string)doc["scene"]!=LodgeScene.Name)
                throw new InvalidDataException("Unknown layout header.");
            if(doc.Count==2 && doc["nodes"]==null) throw new MissingNodes();
            var nodes=doc["nodes"] as JArray;
            if(nodes==null) throw new InvalidDataException("Expected an explicit nodes array.");
            foreach(var token in nodes) {
                var row=token as JObject;
                if(row==null || row["id"]==null || row["changes"]==null || row["changes"].Type!=JTokenType.Integer)
                    throw new InvalidDataException("Missing node identity or change mask.");
                int mask=(int)row["changes"];
                if((mask&LayoutNode.Pose)!=0) { Components(row,"pos","xyz"); Components(row,"rot","xyzw"); Require(row,"parent",JTokenType.String); }
                if((mask&LayoutNode.Size)!=0) Components(row,"scale","xyz");
                if((mask&LayoutNode.Active)!=0) Require(row,"active",JTokenType.Boolean);
                if((mask&LayoutNode.Parent)!=0) Require(row,"parent",JTokenType.String);
            }
            var data=doc.ToObject<LayoutFile>(JsonSerializer.Create(Settings));
            data.Validate(); return data;
        }
        static void Require(JObject row,string name,JTokenType type) {
            if(row[name]==null || row[name].Type!=type) throw new InvalidDataException("Invalid "+name+" in layout row.");
        }
        static void Components(JObject row,string name,string components) {
            Require(row,name,JTokenType.Object);
            foreach(char c in components) {
                var n=row[name][c.ToString()];
                if(n==null || (n.Type!=JTokenType.Integer && n.Type!=JTokenType.Float))
                    throw new InvalidDataException("Missing numeric "+name+"."+c);
            }
        }
        // Compare the snapshot itself, independently of the serializer contract.
        static bool Equal(object a,object b) {
            if(a==null || b==null) return a==b;
            if(a.GetType()!=b.GetType()) return false;
            var list=a as IList;
            if(list!=null) {
                var copy=(IList)b;
                if(list.Count!=copy.Count) return false;
                for(int i=0;i<list.Count;i++) if(!Equal(list[i],copy[i])) return false;
                return true;
            }
            if(a is LayoutFile || a is LayoutNode || a is Lamp) {
                foreach(var f in a.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public))
                    if(!Equal(f.GetValue(a),f.GetValue(b))) return false;
                return true;
            }
            return a.Equals(b);
        }
        internal static string Encode(LayoutFile expected) {
            expected.Validate();
            var json=JsonConvert.SerializeObject(expected,Formatting.Indented,Settings);
            Verify(json,expected); return json;
        }
        internal static void Verify(string json,LayoutFile expected) {
            if(!Equal(expected,Decode(json))) throw new InvalidDataException("Layout round trip lost or changed an override.");
        }
        internal static LayoutFile FurnishedDefault() {
            using(var stream=typeof(LayoutStore).Assembly.GetManifestResourceStream("GiantNest.FurnishedLayout")) {
                if(stream==null) throw new InvalidDataException("Missing embedded furnished layout.");
                using(var reader=new StreamReader(stream)) return Decode(reader.ReadToEnd());
            }
        }
        internal static LayoutFile Read(string file) { return Decode(File.ReadAllText(file)); }
        internal static void WriteSnapshot(string path,string json,LayoutFile expected) {
            string tmp=path+".tmp";
            try {
                File.WriteAllText(tmp,json,new UTF8Encoding(false));
                Verify(File.ReadAllText(tmp),expected); File.Move(tmp,path);
            } finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }
        static bool tested;
        internal static void EnsureTested() {
            if(tested) return;
            SelfTest();
            tested=true;
        }
        static void SelfTest() {
            var sample=new LayoutFile();
            Encode(sample);
            sample.nodes.Add(new LayoutNode {id="location/Alchemy station",parent="@room",changes=7,active=false,
                pos=new Vector3(-2.999f,.017f,5.703f),rot=new Quaternion(0,.70710677f,0,.70710677f),scale=Vector3.one});
            sample.nodes.Add(new LayoutNode {id="candle[1]",parent=sample.nodes[0].id,changes=56,
                light=new Lamp{enabled=true,color=new Color(.1f,.2f,.3f,1),range=2,intensity=12},
                materials=new[]{"wood",null},drake=new string[0]});
            // A schema-1 decoration written by 0.7.1 has no wick field.
            var barrel=new LayoutNode{id="add/00000000000000000000000000000001",asset="9d259e35352d2984b89bea8dd754cadc",
                added=true,active=true,parent="@room",pos=Vector3.right,rot=Quaternion.identity,scale=Vector3.one,changes=7};
            sample.nodes.Add(barrel);
            var legacy=JObject.Parse(Encode(sample));
            foreach(JObject row in legacy["nodes"]) row.Remove("wick");
            Verify(legacy.ToString(),sample);
            sample.nodes.Add(new LayoutNode{id="add/00000000000000000000000000000002",asset=LodgeEditor.Candle,added=true,wick=true,
                parent="@room",rot=Quaternion.identity,scale=Vector3.one,active=true,changes=7});
            sample.nodes.Add(new LayoutNode{id="shell/Raftered%20roof[0]",changes=LayoutNode.Mapping,
                uv=new[]{.5f,1.25f,90f,-.125f,3.5f}});
            var design=new MeshDesign{guid=NativeGeometry.WindowGuid,name=NativeGeometry.WindowName,vertices=1108,submeshes=1,
                material="4f4802557b027ba4eb4a5d9874eb3eb5",ranges=NativeGeometry.WindowRanges,indexHash=0x0DCAFF16u,maxX=.7f};
            sample.nodes.Add(new LayoutNode{id="add/00000000000000000000000000000003",added=true,asset=LodgeEditor.GroupSource,
                parent="@room",rot=Quaternion.identity,scale=Vector3.one,active=true,changes=7});
            sample.nodes.Add(new LayoutNode{id="add/00000000000000000000000000000004",added=true,asset=design.Key(),
                parent=sample.nodes[sample.nodes.Count-1].id,rot=Quaternion.identity,scale=Vector3.one,active=true,changes=39});
            Verify(Encode(sample),sample); // existing unnamed group and original mesh09 recipe
            var previous=MeshDesign.Decode(design.Key());
            if(previous.selectedSubmesh.HasValue || previous.finishes!=null) throw new InvalidDataException("Legacy recipe defaults changed.");
            sample.nodes[sample.nodes.Count-2].groupName="Attic furniture";
            design.submeshes=2;design.selectedSubmesh=1;design.finishes=new[]{design.material};design.sourceFinishes=new[]{design.material};
            sample.nodes[sample.nodes.Count-1].asset=design.Key();
            var restored=MeshDesign.Decode(design.Key());
            if(restored.selectedSubmesh!=1 || restored.finishes[0]!=design.material || restored.sourceFinishes[0]!=design.material)
                throw new InvalidDataException("Submesh recipe round trip lost a material binding.");
            sample.nodes[sample.nodes.Count-1].solid=false; sample.nodes[sample.nodes.Count-1].changes|=LayoutNode.Collision;
            var json=Encode(sample);
            var changed=JObject.Parse(json);
            changed["nodes"][0]["rot"]["w"]=-(float)changed["nodes"][0]["rot"]["w"];
            bool mismatchRejected=false;
            try { Verify(changed.ToString(),sample); }
            catch(InvalidDataException) { mismatchRejected=true; }
            if(!mismatchRejected) throw new InvalidDataException("Changed rotation passed round-trip verification.");
            try { Verify("{\"schema\":1,\"scene\":\"Interior_GiantNestLodge\"}",sample); }
            catch(MissingNodes) { LodgePlugin.Log.LogInfo("Layout codec self-test passed: empty and populated JSON round trips, altered rotation and missing nodes rejected."); return; }
            throw new InvalidDataException("Header-only regression check failed.");
        }
        internal static void Activate(string json,string stamp,LayoutFile expected) {
            Directory.CreateDirectory(DirectoryPath);
            string tmp=Active+"."+stamp+".tmp";
            try {
                File.WriteAllText(tmp,json,new UTF8Encoding(false));
                Verify(File.ReadAllText(tmp),expected);
                if(File.Exists(Active)) File.Replace(tmp,Active,Path.Combine(DirectoryPath,"backup-"+stamp+".json"));
                else File.Move(tmp,Active);
            } finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
