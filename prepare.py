from pathlib import Path
import gzip, hashlib, os, shutil, struct, tempfile, sys
root = Path(__file__).resolve().parent
src = Path(sys.argv[1] if len(sys.argv)>1 else input("Original game folder: ").strip().strip('"')).resolve()
if not (src / "game_scarlett_master.exe").is_file() or src in (root, *root.parents):
    sys.exit("Select the original game folder, separate from the package.")
target = root / "game"
if target.exists(): sys.exit("The game directory already exists.")
tmp = Path(tempfile.mkdtemp(dir=root, prefix="game-pending-"))
try:
    for folder, dirs, files in os.walk(src):
        folder = Path(folder)
        dest = tmp / folder.relative_to(src)
        dest.mkdir(exist_ok=True)
        for name in files:
            f = folder/name
            out = dest/name
            patch = root / "patches" / (f.relative_to(src).as_posix().replace("/","_")+".gz")
            if patch.exists():
                with gzip.open(patch,"rb") as d, f.open("rb") as old, out.open("wb") as new:
                    a,b = d.read(32),d.read(32)
                    h,k=hashlib.sha256(),hashlib.sha256()
                    while block:=old.read(65536):
                        h.update(block)
                        flag=d.read(1)
                        if flag==b"1":
                            mask=d.read(len(block))
                            if len(mask)!=len(block): raise ValueError("Incomplete patch")
                            block=bytes(x^y for x,y in zip(block,mask))
                        elif flag!=b"0": raise ValueError("Invalid patch")
                        k.update(block)
                        new.write(block)
                    if h.digest()!=a or k.digest()!=b or d.read(1): raise ValueError("Incompatible version: "+name)
            else:
                try: os.link(f,out)
                except OSError: shutil.copyfile(f,out)
    for required in ("data.rpf","data/ttdb/ui/platform.ttpf"):
        if not (tmp/required).is_file(): raise ValueError("Missing file: "+required)
    tmp.rename(target)
finally:
    if tmp.exists(): shutil.rmtree(tmp)
print("Setup complete. Open nandomneto.cmd.")
