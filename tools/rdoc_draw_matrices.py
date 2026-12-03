# Run inside RenderDoc's Python: qrenderdoc.exe --python tools/rdoc_draw_matrices.py
# Job file tools/rdoc_job.json: {"capture": ..., "out": <log>, "min_indices": 0, "max_indices": 1e9}
# Logs, for every draw with an index count in the range, its index count, the
# sizes of the textures its pixel stage reads and the first four float
# constants of its vertex stage (usually the object's world-view-projection
# matrix). With the pitch's matrix (world = identity) the object's world
# position follows: W = VP^-1 * WVP.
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
textures = {t.resourceId: t for t in ctl.GetTextures()}


def walk(actions):
    for a in actions:
        yield a
        yield from walk(a.children)


draws = [a for a in walk(ctl.GetRootActions()) if a.flags & rd.ActionFlags.Drawcall]
lo, hi = job.get("min_indices", 0), job.get("max_indices", 1e9)
for a in draws:
    if not lo <= a.numIndices <= hi:
        continue
    ctl.SetFrameEvent(a.eventId, True)
    st = ctl.GetPipelineState()
    tex = []
    for r in st.GetReadOnlyResources(rd.ShaderStage.Pixel):
        rid = r.descriptor.resource
        if rid in textures:
            t = textures[rid]
            tex.append(f"{t.width}x{t.height}:{t.format.Name()}")
    rows = []
    refl = st.GetShaderReflection(rd.ShaderStage.Vertex)
    if refl is not None:
        for i, cb in enumerate(refl.constantBlocks):
            if cb.name != "xe_float_cbuffer":
                continue
            bind = st.GetConstantBlock(rd.ShaderStage.Vertex, i, 0)
            vars = ctl.GetCBufferVariableContents(st.GetGraphicsPipelineObject(), refl.resourceId, rd.ShaderStage.Vertex,
                                                  st.GetShaderEntryPoint(rd.ShaderStage.Vertex), i,
                                                  bind.descriptor.resource, bind.descriptor.byteOffset,
                                                  bind.descriptor.byteSize)
            for v in vars:
                for m in v.members[:4]:
                    rows.append([m.value.f32v[k] for k in range(4)])
    log("eid", a.eventId, "idx", a.numIndices, "tex", ",".join(tex))
    for r in rows:
        log("   ", " ".join(f"{x:.5g}" for x in r))

ctl.Shutdown()
cap.Shutdown()
log("done")
os._exit(0)
