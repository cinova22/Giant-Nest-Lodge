"""Offline bookstore fixtures. A runtime test still needs the installed bundles."""
from pathlib import Path
import math
import re

src = Path(__file__).resolve().parents[1] / "src"
loader = (src / "NativeLibrary.cs").read_text()
deps = (src / "NativeDependencies.cs").read_text()
browser = (src / "LodgeBrowser.cs").read_text()
expected = [
    ("da6df68b2be849b44bee2819d59d88a5", "01", 386, (2.08, 2.16, .56)),
    ("ab67e80480a22b5438f7d954f9960218", "02", 402, (2.03, 1.94, .52)),
]
for guid, number, vertices, size in expected:
    catalogue = "Mesh_Cupboard_" + number
    actual = "SM_Cupboard_" + number + "_LOD0"
    assert re.search(f'guid=="{guid}" && name=="{catalogue}"\\) return "{actual}"', loader)
    def accept(candidate, count, slots, bounds):
        return candidate == actual and count == vertices and slots == 1 and math.dist(size, bounds) <= .01
    assert accept(actual, vertices, 1, size)
    assert not accept("UCX_" + catalogue + "_LOD0_03", 24, 1, size)
    assert not accept(actual.replace("LOD0", "LOD1"), 240, 1, size)
    assert not accept(actual, vertices, 1, (size[0], size[1], .1))
    assert not accept("Mesh_ChMRepL_Torso_02.001", vertices, 1, size)
assert "m.vertexCount!=(first ? 386 : 402)" in loader and "m.subMeshCount!=1" in loader
assert "new Vector3(2.08f,2.16f,.56f)" in loader and "new Vector3(2.03f,1.94f,.52f)" in loader
assert 'const string bookOwner="Item_Read_Book_04_Old"' in loader
assert 'Try<GameObject>(bookOwner' in loader and 'template.name!=bookOwner' in loader
assert '"Book.001"' not in loader and 'IsCollisionMesh(m.name)' in loader
assert "LoadAssetWithSubAssetsAsync<T>(path)" in deps and "Matches(match as Mesh,meshName" in deps
assert "NativeModels.VisualName(row.guid,row.name)" in browser
assert "assets.Mesh(guid,name,vertices,submeshes" in (src / "MeshWorkshop.cs").read_text()
print("Bookstore identity fixtures and resolver/restore wiring passed.")
