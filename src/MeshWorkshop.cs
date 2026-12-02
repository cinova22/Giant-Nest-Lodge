using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace GiantNestLodge {
    [Serializable] internal sealed class MeshDesign {
        public string guid,name,material;
        public int vertices,submeshes;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public int? selectedSubmesh;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string[] finishes;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string[] sourceFinishes;
        public int[] ranges;
        public uint indexHash,vertexHash;
        public float maxX;
        public bool center;
        internal const string Prefix="mesh09/";
        internal string Key() {
            return Prefix+Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this)));
        }
        internal static MeshDesign Decode(string key) {
            if(key==null || !key.StartsWith(Prefix,StringComparison.Ordinal) || key.Length>1024*1024) throw new InvalidDataException("Invalid mesh recipe key.");
            var d=JsonConvert.DeserializeObject<MeshDesign>(Encoding.UTF8.GetString(Convert.FromBase64String(key.Substring(Prefix.Length))));
            if(d==null || !LodgeEditor.IsGuid(d.guid) || !LodgeEditor.IsGuid(d.material) || string.IsNullOrEmpty(d.name) ||
                d.vertices<1 || d.submeshes<1 || !LayoutFile.Finite(d.maxX) || d.maxX<0 || (d.ranges!=null && (d.ranges.Length==0 || d.ranges.Length%2!=0)))
                throw new InvalidDataException("Incomplete native mesh recipe.");
            if(d.selectedSubmesh.HasValue && (d.selectedSubmesh.Value<0 || d.selectedSubmesh.Value>=d.submeshes || d.ranges==null))
                throw new InvalidDataException("Invalid extraction submesh.");
            if(d.finishes!=null && (d.finishes.Length!=(d.ranges==null ? d.submeshes : 1) || Array.Exists(d.finishes,k=>!LodgeEditor.IsGuid(k))))
                throw new InvalidDataException("Invalid mesh material assignments.");
            if(d.sourceFinishes!=null && (d.finishes==null || d.sourceFinishes.Length!=d.finishes.Length || Array.Exists(d.sourceFinishes,k=>k!=null && !LodgeEditor.IsGuid(k))))
                throw new InvalidDataException("Invalid native material references.");
            return d;
        }
        internal static bool IsKey(string key) {
            if(LodgeEditor.IsGuid(key) || key==LodgeEditor.GroupSource || key==LodgeEditor.AtticSource || key==LodgeEditor.GroundSource) return true;
            try { Decode(key); return true; } catch(Exception) { return false; }
        }
        internal void Build(NativeModels assets,Action<Mesh,bool> use,Action<string> fail) {
            assets.Mesh(guid,name,vertices,submeshes,delegate(Mesh m) {
                if(ranges==null) { use(m,false); return; }
                NativeGeometry.Read(m,delegate(NativeGeometry data) {
                    data=data.Slice(m,selectedSubmesh??-1);
                    if(data.hash!=indexHash || Hash(data.vertices)!=vertexHash) throw new InvalidDataException("Mesh bytes differ from the saved extraction.");
                    use(data.Extract(name+" cut",ranges,maxX,center,0,0),true);
                },fail);
            },fail);
        }
        internal void Materials(NativeArt art,Action<Material[]> use,Action<string> fail,bool fresh=false) {
            int count=ranges==null ? submeshes : 1;
            var result=new Material[count]; int remaining=count; bool failed=false;
            for(int i=0;i<count;i++) {
                int slot=i; string guid=finishes==null ? material : finishes[i]; var row=NativeLibrary.Record(guid);
                Action<Material> finish=delegate(Material m){
                    if(failed || result[slot]) return;
                    result[slot]=m; if(--remaining==0) use(result);
                };
                Action<string> reject=delegate(string why){if(!failed) {failed=true;fail(why);}};
                if(fresh) art.PersistentMaterial(guid,finish,reject);
                else art.Get<Material>(guid,row==null ? guid : row.name,finish,reject);
            }
        }
        internal static uint Hash(byte[] bytes) {
            uint hash=2166136261; foreach(byte b in bytes) hash=unchecked((hash^b)*16777619); return hash;
        }
        internal static string Folder { get { return Path.Combine(LayoutStore.DirectoryPath,"mesh-recipes"); } }
        internal void Save(string label) {
            if(string.IsNullOrEmpty(label) || label.Length>64 || label.Trim()!=label || label.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                Path.GetFileName(label)!=label || label=="." || label=="..") throw new InvalidDataException("Choose a simple recipe filename.");
            Directory.CreateDirectory(Folder);
            using(var f=new FileStream(Path.Combine(Folder,label+".json"),FileMode.CreateNew,FileAccess.Write))
            using(var w=new StreamWriter(f)) w.WriteLine(JsonConvert.SerializeObject(this,Formatting.Indented));
        }
    }
    // Weld only connectivity keys. Extraction still uses the original split render vertices.
    internal sealed class MeshComponents {
        internal readonly List<List<int>> parts=new List<List<int>>();
        readonly int[] parents;
        int Root(int x) {
            while(x!=parents[x]) { parents[x]=parents[parents[x]]; x=parents[x]; } return x;
        }
        internal MeshComponents(NativeGeometry data) {
            int count=data.vertices.Length/36;
            parents=new int[count];
            var weld=new Dictionary<Vector3Int,int>();
            for(int i=0;i<count;i++) {
                var k=Vector3Int.RoundToInt(data.Position(i)*100000f); int prior;
                parents[i]=weld.TryGetValue(k,out prior) ? prior : i; weld[k]=parents[i];
            }
            for(int i=0;i<data.indices.Length/2;i+=3) {
                int a=Root(data.Index(i)); parents[Root(data.Index(i+1))]=a; parents[Root(data.Index(i+2))]=a;
            }
            var groups=new Dictionary<int,List<int>>();
            for(int i=0;i<data.indices.Length/2;i+=3) {
                int k=Root(data.Index(i)); List<int> entries;
                if(!groups.TryGetValue(k,out entries)) { entries=new List<int>(); parts.Add(entries); groups[k]=entries; }
                entries.Add(i);
            }
        }
        internal int[] Ranges(HashSet<int> selected) {
            var offsets=new List<int>();
            foreach(int i in selected) offsets.AddRange(parts[i]); offsets.Sort();
            var runs=new List<int>();
            foreach(int o in offsets) {
                int n=runs.Count;
                if(n!=0 && runs[n-2]+runs[n-1]==o) runs[n-1]+=3;
                else { runs.Add(o); runs.Add(3); }
            }
            return runs.ToArray();
        }
    }
    // A placement owns only meshes produced by extraction or private UV editing.
    internal sealed class LodgeMeshOwner : MonoBehaviour {
        internal Mesh owned;
        void OnDestroy() { if(owned) Destroy(owned); }
    }
}
