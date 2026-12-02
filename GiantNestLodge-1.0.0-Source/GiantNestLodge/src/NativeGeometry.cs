using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace GiantNestLodge {
    // Values in ranges are global index-buffer entries, not byte or triangle offsets.
    internal sealed class NativeGeometry {
        internal const string WindowGuid="205334a858f964f4b8f032bd186204fa", DoorGuid="8bc860f243e3d3349869274e561b6987";
        internal const string WindowName="Mesh_Arch_Cuanacht_Window_01_LOD0", DoorName="Mesh_Arch_Forlorn_Door_01_LOD0";
        internal static readonly int[] WindowRanges={750,894,2394,978,3414,84};
        internal static readonly int[] DoorRanges={3474,72,3546,720,5058,90,5148,348};
        internal readonly byte[] vertices,indices;
        internal readonly uint hash;
        NativeGeometry(byte[] v,byte[] i) {
            vertices=v; indices=i;
            uint h=2166136261u; foreach(byte x in i) h=unchecked((h^x)*16777619u); hash=h;
        }
        static bool Attribute(Mesh m,VertexAttribute a,VertexAttributeFormat fmt,int dim,int offset) {
            return m.HasVertexAttribute(a) && m.GetVertexAttributeStream(a)==0 && m.GetVertexAttributeOffset(a)==offset &&
                m.GetVertexAttributeFormat(a)==fmt && m.GetVertexAttributeDimension(a)==dim;
        }
        internal static void Read(Mesh m,Action<NativeGeometry> use,Action<string> fail) {
            try {
                if(!m || m.vertexBufferCount!=1 || m.GetVertexBufferStride(0)!=36 || m.indexFormat!=IndexFormat.UInt16 ||
                    !Attribute(m,VertexAttribute.Position,VertexAttributeFormat.Float32,3,0) ||
                    !Attribute(m,VertexAttribute.Normal,VertexAttributeFormat.Float16,4,12) ||
                    !Attribute(m,VertexAttribute.Tangent,VertexAttributeFormat.Float16,4,20) ||
                    !Attribute(m,VertexAttribute.TexCoord0,VertexAttributeFormat.Float32,2,28))
                    throw new InvalidDataException("Unsupported vertex layout or index format.");
                int count=0;
                for(int s=0;s<m.subMeshCount;s++) {
                    var d=m.GetSubMesh(s);
                    if(d.topology!=MeshTopology.Triangles || d.baseVertex!=0) throw new InvalidDataException("Expected triangles with zero base vertex.");
                    count=Math.Max(count,checked(d.indexStart+d.indexCount));
                }
                if(count<3 || count%3!=0 || count>3000000 || !SystemInfo.supportsAsyncGPUReadback) throw new InvalidDataException("Unsupported buffer size or graphics readback.");
                int indexBytes=checked(count*2);
                ReadBuffer(m.GetVertexBuffer(0),checked(m.vertexCount*36),delegate(byte[] v) {
                    if(!m) { fail("Source unloaded during readback."); return; }
                    ReadBuffer(m.GetIndexBuffer(),indexBytes,delegate(byte[] i){use(new NativeGeometry(v,i));},fail);
                },fail);
            } catch(Exception ex) { fail(ex.Message); }
        }
        internal static void ReadBuffer(GraphicsBuffer b,int size,Action<byte[]> use,Action<string> fail) {
            try {
                AsyncGPUReadback.Request(b,size,0,delegate(AsyncGPUReadbackRequest req) {
                    try {
                        if(req.hasError) throw new IOException("GPU readback failed.");
                        var bytes=req.GetData<byte>();
                        if(bytes.Length!=size) throw new IOException("Incomplete GPU readback.");
                        var copy=new byte[size]; bytes.CopyTo(copy); use(copy);
                    } catch(Exception ex) { fail(ex.Message); }
                    finally { b.Dispose(); }
                });
            } catch { b.Dispose(); throw; }
        }
        internal NativeGeometry Slice(Mesh mesh,int sub) {
            if(sub<0) return this;
            if(sub>=mesh.subMeshCount) throw new InvalidDataException("Submesh index no longer exists.");
            var region=mesh.GetSubMesh(sub);
            var bytes=new byte[checked(region.indexCount*2)];
            Buffer.BlockCopy(indices,checked(region.indexStart*2),bytes,0,bytes.Length);
            return new NativeGeometry(vertices,bytes);
        }
        internal int Index(int i) { return BitConverter.ToUInt16(indices,i*2); }
        internal Vector3 Position(int n) {
            int p=n*36; return new Vector3(BitConverter.ToSingle(vertices,p),BitConverter.ToSingle(vertices,p+4),BitConverter.ToSingle(vertices,p+8));
        }
        Vector4 Half4(int p) {
            return new Vector4(Mathf.HalfToFloat(BitConverter.ToUInt16(vertices,p)),Mathf.HalfToFloat(BitConverter.ToUInt16(vertices,p+2)),
                Mathf.HalfToFloat(BitConverter.ToUInt16(vertices,p+4)),Mathf.HalfToFloat(BitConverter.ToUInt16(vertices,p+6)));
        }
        internal Mesh Extract(string name,int[] ranges,float maxX,bool center,int expectedVerts,int expectedTris) {
            var map=new Dictionary<int,int>(); var ids=new List<int>(); var pts=new List<Vector3>();
            var normals=new List<Vector3>(); var tan=new List<Vector4>(); var uv=new List<Vector2>();
            if(ranges==null || ranges.Length==0 || ranges.Length%2!=0) throw new InvalidDataException("Expected start/count pairs.");
            int end=0;
            for(int r=0;r<ranges.Length;r+=2) {
                int start=ranges[r],count=ranges[r+1];
                if(start<end || start%3!=0 || count<3 || count%3!=0 || start>indices.Length/2-count) throw new InvalidDataException("Invalid or overlapping triangle ranges.");
                end=start+count;
                for(int i=start;i<end;i+=3) {
                    if(maxX>0 && (Mathf.Abs(Position(Index(i)).x)>maxX || Mathf.Abs(Position(Index(i+1)).x)>maxX || Mathf.Abs(Position(Index(i+2)).x)>maxX)) continue;
                    for(int j=i;j<i+3;j++) {
                        int v=Index(j),sub;
                        if(!map.TryGetValue(v,out sub)) {
                            sub=pts.Count; map.Add(v,sub); pts.Add(Position(v)); normals.Add(Half4(v*36+12)); tan.Add(Half4(v*36+20));
                            uv.Add(new Vector2(BitConverter.ToSingle(vertices,v*36+28),BitConverter.ToSingle(vertices,v*36+32)));
                        }
                        ids.Add(sub);
                    }
                }
            }
            if(pts.Count==0 || (expectedVerts>0 && pts.Count!=expectedVerts) || (expectedTris>0 && ids.Count!=3*expectedTris))
                throw new InvalidDataException("Unexpected extracted vertices/triangles: "+pts.Count+"/"+ids.Count/3);
            if(center) {
                Bounds bounds=new Bounds(pts[0],Vector3.zero);
                foreach(var p in pts) bounds.Encapsulate(p);
                for(int i=0;i<pts.Count;i++) pts[i]-=bounds.center;
            }
            var mesh=new Mesh{name=name}; mesh.SetVertices(pts); mesh.SetNormals(normals); mesh.SetTangents(tan); mesh.SetUVs(0,uv);
            mesh.SetTriangles(ids,0); mesh.RecalculateBounds(); return mesh;
        }
        internal Mesh Approved(bool window) {
            if(window && (vertices.Length!=39888 || indices.Length!=7080 || hash!=0x0DCAFF16u)) throw new InvalidDataException("Cuanacht source fingerprint mismatch.");
            if(window) {
                var stage=Extract("Window range check",WindowRanges,0,false,616,652);
                UnityEngine.Object.Destroy(stage);
            }
            if(!window && vertices.Length!=1803*36) throw new InvalidDataException("Forlorn source fingerprint mismatch.");
            var m=Extract(window ? "GNL_Cuanacht_Window_Trimless" : "GNL_Forlorn_Ring",window ? WindowRanges : DoorRanges,
                window ? .70f : 0,!window,window ? 486 : 262,window ? 456 : 410);
            var size=window ? new Vector3(1.341f,1.815f,.155f) : new Vector3(.367f,.397f,.093f);
            if((m.bounds.size-size).magnitude>.018f) { UnityEngine.Object.Destroy(m); throw new InvalidDataException("Extracted dimensions differ from approved recipe."); }
            return m;
        }
    }
}
