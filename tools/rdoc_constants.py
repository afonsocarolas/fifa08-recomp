# Run inside RenderDoc's Python: qrenderdoc.exe --python tools/rdoc_constants.py
# Job file tools/rdoc_job.json: {"capture": ..., "out": <log>, "eids": [..] (optional),
#   "count": 5}
# Logs the shader constants (every cbuffer of the vertex and pixel stage) of
# some draws: the given eids, or the `count` draws with the most indices.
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


def walk(actions):
    for a in actions:
        yield a
        yield from walk(a.children)


draws = [a for a in walk(ctl.GetRootActions()) if a.flags & rd.ActionFlags.Drawcall]
eids = job.get("eids") or [a.eventId for a in sorted(draws, key=lambda a: -a.numIndices)[:job.get("count", 5)]]


def dump_vars(vars, indent):
    for v in vars:
        if v.members:
            log(indent + v.name)
            dump_vars(v.members, indent + "  ")
            continue
        vals = [v.value.f32v[i] for i in range(v.rows * v.columns)]
        if any(abs(x) > 1e-9 for x in vals):
            log(indent + v.name, " ".join(f"{x:.6g}" for x in vals))


for eid in eids:
    ctl.SetFrameEvent(eid, True)
    st = ctl.GetPipelineState()
    act = next((a for a in draws if a.eventId == eid), None)
    log("=== eid", eid, "indices", act.numIndices if act else "?")
    for stage in (rd.ShaderStage.Vertex, rd.ShaderStage.Pixel):
        refl = st.GetShaderReflection(stage)
        if refl is None:
            continue
        for i, cb in enumerate(refl.constantBlocks):
            bind = st.GetConstantBlock(stage, i, 0)
            vars = ctl.GetCBufferVariableContents(st.GetGraphicsPipelineObject(), refl.resourceId, stage,
                                                  st.GetShaderEntryPoint(stage), i, bind.descriptor.resource,
                                                  bind.descriptor.byteOffset, bind.descriptor.byteSize)
            log(" stage", str(stage), "cb", i, cb.name)
            dump_vars(vars, "   ")

ctl.Shutdown()
cap.Shutdown()
log("done")
os._exit(0)
