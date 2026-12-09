"""A small client for OpenScreen's agent tools (`openscreen mcp`, MCP over stdio), for the edit scripts.

OpenScreen needs a display and a session bus even to serve its tools, so the server is started in a
private session (dbus-run-session, xvfb-run) with its own profile, as the takes are recorded.

    with OpenScreen(profile_dir) as o:
        p = o.call("createProject", videoPath=..., title=...)
        o.call("addZoom", projectId=p["projectId"], startSec=1, endSec=4)

A result's JSON text is returned parsed; images in a result are written to `image_dir` and their paths
are returned under "_images".
"""
import base64, json, os, subprocess, sys, threading


class OpenScreen:
    def __init__(self, profile, image_dir=None, binary="/opt/Openscreen/openscreen", log=None):
        self.profile, self.binary = os.path.abspath(profile), binary
        self.image_dir = image_dir or os.path.join(self.profile, "frames")
        self.log = log or os.path.join(self.profile, "mcp.err")
        self._id, self._images = 0, 0

    def __enter__(self):
        os.makedirs(self.profile, exist_ok=True); os.makedirs(self.image_dir, exist_ok=True)
        env = dict(os.environ, XDG_CONFIG_HOME=self.profile + "/c", XDG_DATA_HOME=self.profile + "/d",
                   XDG_CACHE_HOME=self.profile + "/s")
        env.pop("DISPLAY", None); env.pop("WAYLAND_DISPLAY", None)
        self.p = subprocess.Popen(
            ["dbus-run-session", "--", "xvfb-run", "-a", "-s", "-screen 0 1920x1080x24", self.binary, "mcp"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=open(self.log, "ab"), env=env, text=True,
            start_new_session=True)
        self._rpc("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                                 "clientInfo": {"name": "railreader2-demo", "version": "1"}})
        self._send({"jsonrpc": "2.0", "method": "notifications/initialized"})
        return self

    def __exit__(self, *a):
        try:
            self.p.stdin.close(); self.p.wait(timeout=15)
        except Exception:
            os.killpg(self.p.pid, 15)

    def _send(self, o):
        self.p.stdin.write(json.dumps(o) + "\n"); self.p.stdin.flush()

    def _rpc(self, method, params):
        self._id += 1
        self._send({"jsonrpc": "2.0", "id": self._id, "method": method, "params": params})
        while True:
            line = self.p.stdout.readline()
            if not line:
                raise RuntimeError("openscreen mcp ended; see " + self.log)
            try:
                o = json.loads(line)
            except ValueError:
                continue
            if o.get("id") == self._id:
                if "error" in o:
                    raise RuntimeError(f"{method}: {o['error']}")
                return o["result"]

    def call(self, tool, **args):
        r = self._rpc("tools/call", {"name": tool, "arguments": args})
        out, images = None, []
        for c in r.get("content", []):
            if c["type"] == "text":
                try:
                    v = json.loads(c["text"])
                except ValueError:
                    v = c["text"]
                out = v if out is None else out
            elif c["type"] == "image":
                self._images += 1
                ext = c.get("mimeType", "image/png").split("/")[-1]
                path = os.path.join(self.image_dir, f"{tool}-{os.getpid()}-{self._images}.{ext}")
                open(path, "wb").write(base64.b64decode(c["data"]))
                images.append(path)
        if r.get("isError"):
            raise RuntimeError(f"{tool}: {out}")
        if images:
            out = out if isinstance(out, dict) else {"text": out}
            out["_images"] = images
        return out


if __name__ == "__main__":  # osmcp.py PROFILE TOOL '{"json": "args"}'
    with OpenScreen(sys.argv[1]) as o:
        print(json.dumps(o.call(sys.argv[2], **json.loads(sys.argv[3] if len(sys.argv) > 3 else "{}")), indent=1))
