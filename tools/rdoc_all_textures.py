# Run inside RenderDoc's Python: qrenderdoc.exe --python tools/rdoc_all_textures.py
# Job file tools/rdoc_job.json: {"capture": ..., "out": <log>, "save_dir": <folder>,
#   "min_aspect": 2}
# Saves every texture in the capture that is at least min_aspect times taller
# than wide (like goal post or pole textures) as a PNG, plus its raw mip data.
import json
import os
import sys
import traceback

import renderdoc as rd

HERE = (os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals()
        else os.path.join(os.path.expanduser("~"), "Documents", "fifa08-recomp", "tools"))
job = json.load(open(os.path.join(HERE, "rdoc_job.json"), encoding="utf-8-sig"))
out = open(job["out"], "w")


def log(*a):
    print(*a, file=out)
    out.flush()


def excepthook(kind, value, tb):
    log("".join(traceback.format_exception(kind, value, tb)))
    os._exit(1)


sys.excepthook = excepthook

cap = rd.OpenCaptureFile()
cap.OpenFile(job["capture"], "", None)
status, ctl = cap.OpenCapture(rd.ReplayOptions(), None)
save = job["save_dir"]
os.makedirs(save, exist_ok=True)
aspect = job.get("min_aspect", 2)
n = 0
for t in ctl.GetTextures():
    if t.width < 8 or t.height < aspect * t.width or "BC" not in t.format.Name():
        continue
    rid = str(t.resourceId).split("::")[-1]
    name = f"t{rid}_{t.width}x{t.height}_{t.format.Name()}"
    s = rd.TextureSave()
    s.resourceId = t.resourceId
    s.destType = rd.FileType.PNG
    s.alpha = rd.AlphaMapping.Discard
    s.mip = 0
    try:
        ctl.SaveTexture(s, os.path.join(save, name + ".png"))
        open(os.path.join(save, name + ".mip0.bin"), "wb").write(bytes(ctl.GetTextureData(t.resourceId, rd.Subresource(0, 0, 0))))
        n += 1
        log(name, t.mips)
    except Exception as e:
        log(name, "failed", e)
log("saved", n)
ctl.Shutdown()
cap.Shutdown()
os._exit(0)
