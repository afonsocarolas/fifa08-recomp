# Run inside RenderDoc's Python: qrenderdoc.exe --python tools/rdoc_pick.py
# Job file tools/rdoc_job.json: {"capture": ..., "out": <log>, "save_dir": <folder>,
#   "pixels": [[x, y], ...]}  (pixels in the main colour target; empty = only save it)
# Saves the colour target of the biggest scene pass as scene.png, then for each
# pixel lists the draws that touched it (pixel history) and saves the textures
# the pixel stage of the last one reads, to find which texture an object uses.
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
textures = {t.resourceId: t for t in ctl.GetTextures()}


def walk(actions):
    for a in actions:
        yield a
        yield from walk(a.children)


draws = [a for a in walk(ctl.GetRootActions()) if a.flags & rd.ActionFlags.Drawcall]
log("draws", len(draws))

# The colour target written by the most draws = the main scene.
count = {}
for a in draws:
    for o in a.outputs:
        if o != rd.ResourceId.Null():
            count[o] = count.get(o, 0) + 1
target = max(count, key=count.get)
t = textures[target]
log("scene target", target, t.width, t.height, t.format.Name(), "draws", count[target])
last = max(a.eventId for a in draws if target in a.outputs)


def save_tex(rid, path, eid):
    ctl.SetFrameEvent(eid, True)
    s = rd.TextureSave()
    s.resourceId = rid
    s.destType = rd.FileType.PNG
    s.alpha = rd.AlphaMapping.Discard
    s.mip = 0
    ctl.SaveTexture(s, path)


save_tex(target, os.path.join(save, "scene.png"), last)

for x, y in job.get("pixels", []):
    hist = ctl.PixelHistory(target, x, y, rd.Subresource(0, 0, 0), rd.CompType.Typeless)
    eids = []
    for m in hist:
        if m.Passed() and m.eventId not in eids:
            eids.append(m.eventId)
    log("pixel", x, y, "events", eids)
    for eid in eids[-3:]:
        ctl.SetFrameEvent(eid, True)
        st = ctl.GetPipelineState()
        act = next((a for a in draws if a.eventId == eid), None)
        log("  eid", eid, act.GetName(ctl.GetStructuredFile()) if act else "?", "indices", act.numIndices if act else 0)
        ro = st.GetReadOnlyResources(rd.ShaderStage.Pixel)
        for i, r in enumerate(ro):
            rid = r.descriptor.resource
            if rid == rd.ResourceId.Null() or rid not in textures:
                continue
            tx = textures[rid]
            name = f"e{eid}_{i}_{tx.width}x{tx.height}.png"
            log("    tex", i, rid, tx.width, tx.height, tx.format.Name(), name)
            try:
                save_tex(rid, os.path.join(save, name), eid)
            except Exception as e:
                log("    save failed", e)

for rid_s in job.get("raw", []):
    for rid, tx in textures.items():
        if str(rid) == rid_s:
            for mip in range(tx.mips):
                data = ctl.GetTextureData(rid, rd.Subresource(mip, 0, 0))
                open(os.path.join(save, f"raw_{rid_s.split('::')[-1]}_mip{mip}.bin"), "wb").write(bytes(data))
            log("raw saved", rid_s, tx.mips)
ctl.Shutdown()
cap.Shutdown()
log("done")
os._exit(0)
