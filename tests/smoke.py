"""Windows integration test of the single DLL. Requires Python 3.11 and websockets >=15."""

import json
import os
import socket
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import parse_qs, unquote, urlsplit
from urllib.request import Request, urlopen

from websockets.sync.client import connect

ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT / "bin/Release/net35/stick.plugins.dglab.dll"
GAME = os.getenv("STICK_GAME_DIR")
HOST = (
    [sys.executable, ROOT / "tests/mono_check.py", GAME]
    if GAME
    else [ROOT / "obj/LinkHost.exe"]
)


def available():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def timing(ws, send, read, recv):
    """The App acknowledges when finished. A and B play independently."""

    def silent(channel, frames, replace=False):
        send(f"silent {channel} {frames}" + (" replace" if replace else ""))
        req = recv()["data"]
        assert req["data"]["d"] == frames * 100 and req["data"]["c"] == channel - 1
        assert req["data"]["im"] is replace
        return req["reqId"]

    def reply(req, **data):
        ws.send(
            json.dumps(
                {
                    "type": "message",
                    "data": {
                        "t": "resp",
                        "reqId": req,
                        **(data or {"result": {"reason": "completed"}}),
                    },
                }
            )
        )

    def health():
        send("health")
        return read()

    # Over two minutes of queued, silent frames. Full A must not block B or replacement.
    send("flood")
    for _ in range(128):
        req = recv()["data"]["data"]
        assert req["c"] == 0 and req["d"] == 1000
    assert read() == "PulseQueueFullException"
    reply(silent(2, 1))
    # Superseded requests never report completion. They must not stop their replacement.
    silent(1, 1, True)
    first = silent(1, 35, True)
    # A routine status patch must preserve the per-binding queue.
    ws.send(
        json.dumps(
            {
                "type": "message",
                "data": {
                    "t": "ev",
                    "ev": "slots.patch",
                    "slots": [{"slotId": "x", "props": {"intensityA": 2}}],
                },
            }
        )
    )
    second = silent(1, 55)
    tail = silent(1, 1)
    parallel = silent(2, 90)
    time.sleep(3.6)
    reply(first)
    time.sleep(5.8)
    reply(parallel)
    reply(second)
    reply(tail)
    time.sleep(0.1)
    state = health()
    assert state == "ok", state

    # A long A must not delay detection of a missing B acknowledgement.
    long_a = silent(1, 95)
    silent(2, 1)
    time.sleep(8.65)
    state = health()
    assert "B" in state and "timeout" in state, state
    reply(long_a)
    time.sleep(0.1)
    assert health() == "ok"
    print("V4 delayed, queued, replaced and missing replies OK", flush=True)


def check(version, bundled, abrupt, official=False):
    with tempfile.TemporaryDirectory() as temp:
        port = int(os.getenv("DGLAB_TEST_PORT") or available())
        host = "0.0.0.0" if os.getenv("DGLAB_TEST_LAN") else "127.0.0.1"
        cmd = [*HOST, DLL, str(port), version]
        if bundled:
            Path(temp, "config.toml").write_text(
                f'[Misc]\nPORT={port}\nHOST="{host}"\nSHOW_QR=false\n'
            )
            cmd.append(temp)
            if official:
                cmd.append("official")
        proc = subprocess.Popen(
            cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, cwd=temp
        )

        def read():
            line = proc.stdout.readline().strip()
            assert line, proc.poll()
            return line

        def send(text):
            proc.stdin.write(text + "\n")
            proc.stdin.flush()

        try:
            qr = read()
            while not qr.startswith("https://"):
                qr = read()
            url = (
                parse_qs(urlsplit(qr).query)["url"][0]
                if version == "v4"
                else unquote(qr.split("#")[-1])
            )
            with connect(url, proxy=None, open_timeout=4, close_timeout=2) as ws:

                def recv():
                    return json.loads(ws.recv(timeout=2))

                hello, bound = recv(), recv()
                if version == "v4":
                    assert (
                        hello["type"] == "hello"
                        and bound["type"] == "controller_attached"
                    )

                    def event(name, **data):
                        raw = json.dumps(
                            {"type": "message", "data": {"t": "ev", "ev": name, **data}}
                        )
                        ws.send([raw[:8], raw[8:]])

                    event(
                        "devices.snapshot",
                        devices=[
                            {
                                "slotId": "x",
                                "type": "COYOTE_030",
                                "slotState": {
                                    "hasDevice": True,
                                    "channelA": {"intensityMax": 8},
                                },
                            }
                        ],
                    )
                    event(
                        "slots.patch",
                        slots=[
                            {
                                "slotId": "x",
                                "props": {"intensityA": 2},
                                "slotState": {"channelA": {"isMuted": False}},
                            }
                        ],
                    )
                    ws.send('{"type":"ping"}')
                    assert recv()["type"] == "pong"
                else:
                    assert hello["message"] == "targetId" and bound["message"] == "200"
                    ws.send(
                        json.dumps(dict(bound, type="msg", message="strength-2+0+8+8"))
                    )
                for _ in range(10):
                    send("state")
                    if read() == "1 2 8":
                        break
                    time.sleep(0.1)
                else:
                    raise AssertionError("Bad state")
                if version == "v4":
                    send("sync")
                    req = recv()["data"]
                    assert req["m"] == "devices.get"
                    snapshot = {
                        "slotId": "x",
                        "name": "Test",
                        "type": "COYOTE_030",
                        "props": {"intensityA": 2},
                        "slotState": {
                            "hasDevice": True,
                            "channelA": {"intensityMax": 8},
                        },
                    }
                    ws.send(
                        json.dumps(
                            {
                                "type": "message",
                                "data": {
                                    "t": "resp",
                                    "reqId": req["reqId"],
                                    "result": {"devices": [snapshot]},
                                },
                            }
                        )
                    )
                    time.sleep(0.1)
                if version == "v4" and not abrupt:

                    def route(muted, expected, command="route"):
                        event(
                            "slots.patch",
                            slots=[
                                {
                                    "slotId": "x",
                                    "slotState": {
                                        "channelA": {"isMuted": bool(muted & 1)},
                                        "channelB": {"isMuted": bool(muted & 2)},
                                    },
                                }
                            ],
                        )
                        ws.send('{"type":"ping"}')
                        assert recv()["type"] == "pong"
                        for _ in range(20):
                            send(command)
                            state = read()
                            if state == f"{muted} {expected}":
                                return
                            time.sleep(0.05)
                        raise AssertionError((command, muted, expected, state))

                    def damage(expected):
                        send("damage")
                        assert read() == str(expected)
                        for c in (0, 1):
                            if not (expected & (1 << c)):
                                continue
                            req = recv()["data"]
                            frame = req["data"]
                            assert frame["s"] == "x" and frame["c"] == c
                            assert frame["d"] == 200 and frame["t"] == 0
                            assert frame["v"] == [
                                "5C5C5C5C54545454",
                                "6060606051515151",
                            ]
                            ws.send(
                                json.dumps(
                                    {
                                        "type": "message",
                                        "data": {
                                            "t": "resp",
                                            "reqId": req["reqId"],
                                            "result": {"reason": "completed"},
                                        },
                                    }
                                )
                            )

                    route(0, 3, "arm")
                    damage(3)
                    route(2, 1)
                    damage(1)
                    route(0, 1)
                    damage(1)
                    route(1, 2, "arm")
                    damage(2)
                    route(3, 0)
                    damage(0)
                    route(0, 3, "arm")
                    # State changes after queuing an A+B event, before the next UI poll.
                    event(
                        "slots.patch",
                        slots=[
                            {
                                "slotId": "x",
                                "slotState": {"channelA": {"isMuted": True}},
                            }
                        ],
                    )
                    ws.send('{"type":"ping"}')
                    assert recv()["type"] == "pong"
                    time.sleep(0.1)
                    damage(2)
                    route(0, 2)
                    route(0, 3, "arm")
                    timing(ws, send, read, recv)
                    if official:
                        send("invalid")
                        assert read() == "Frequency outside 10-240 (HTTP 422)"
                send("save")
                assert read() == "saved"
                send("pulse")
                wave = recv()
                assert "0A0A0A0A00000000" in str(wave)
                send("stop")
                stop = [recv() for _ in range(4)]
                if version == "v4":
                    assert [m["data"]["m"] for m in stop] == ["device.op.clear"] * 2 + [
                        "device.op"
                    ] * 2
                    assert [m["data"]["data"]["v"] for m in stop[2:]] == [0, 0]
                else:
                    assert [m["message"] for m in stop] == [
                        "clear-1",
                        "clear-2",
                        "strength-1+2+0",
                        "strength-2+2+0",
                    ]
                send("expired")
                assert read() == "new"
                if version == "v4" and not abrupt:
                    sensor = {
                        "slotId": "bm",
                        "type": "BMTR_1",
                        "props": {"pressure": 27},
                    }
                    for kind, mask, level in [("OVC_1", 3, 2), ("PANTHER_1", 1, 20)]:
                        current = {
                            "slotId": "v",
                            "name": kind,
                            "type": kind,
                            "props": {
                                "intensity": 20,
                                "intensityA": 2,
                                "intensityB": 0,
                            },
                            "slotState": {"hasDevice": True},
                        }
                        event("devices.snapshot", devices=[sensor, current])
                        for _ in range(20):
                            send("device")
                            if read() == f"{kind} {mask} 27":
                                break
                            time.sleep(0.1)
                        else:
                            raise AssertionError(kind + " discovery")
                        send("state")
                        assert read().startswith(f"1 {level} ")
                        send("pulseB" if mask == 3 else "pulse")
                        op = recv()["data"]["data"]
                        assert op["s"] == "v" and op["c"] == (1 if mask == 3 else 0)
                        send("stop")
                        channels = [
                            recv()["data"]["data"]["c"]
                            for _ in range(4 if mask == 3 else 2)
                        ]
                        assert channels == ([0, 1, 0, 1] if mask == 3 else [0, 0])
                if abrupt:
                    proc.kill()
            if not abrupt:
                for _ in range(20):
                    send("state")
                    if read().startswith("0 "):
                        break
                    time.sleep(0.1)
                else:
                    raise AssertionError("Stale state")
                time.sleep(0.75)
                send("qr")
                qr = read()
                url = (
                    parse_qs(urlsplit(qr).query)["url"][0]
                    if version == "v4"
                    else unquote(qr.split("#")[-1])
                )
                with connect(url, proxy=None, open_timeout=4, close_timeout=2) as other:
                    assert (
                        json.loads(other.recv(timeout=2))["clientId"]
                        != hello["clientId"]
                    )
                    other.recv(timeout=2)
                    if version == "v4":
                        other.send(
                            json.dumps(
                                {
                                    "type": "message",
                                    "data": {
                                        "t": "ev",
                                        "ev": "devices.snapshot",
                                        "devices": [snapshot],
                                    },
                                }
                            )
                        )
                    for _ in range(20):
                        send("expired")
                        if read() == "new":
                            break
                        time.sleep(0.1)
                    else:
                        raise AssertionError("Binding reused")
                    send("exit")
            code = proc.wait(10)
            assert code == 0 or abrupt
        finally:
            if proc.poll() is None:
                proc.stdin.close()
                proc.wait(10)
        for _ in range(100):
            time.sleep(0.1)
            with socket.socket() as s:
                s.settimeout(0.3)
                if s.connect_ex(("127.0.0.1", port)) != 0:
                    break
        else:
            raise AssertionError("Orphaned relay")
        if bundled:
            # A PyInstaller parent can still be cleaning up after the server closes its port.
            executable = next(Path(temp).glob("*/*.exe"))
            for _ in range(100):
                try:
                    executable.unlink()
                    break
                except PermissionError:
                    time.sleep(0.1)
            else:
                raise AssertionError("Relay executable still in use")
            assert "SHOW_QR=false" in Path(temp, "config.toml").read_text()
        else:
            assert not list(Path(temp).iterdir())
        print(
            version,
            "official" if official else "bundled" if bundled else "direct",
            "abrupt" if abrupt else "normal",
            "OK",
            flush=True,
        )


def editor():
    with tempfile.TemporaryDirectory() as temp:
        path = Path(temp, "waves.json")
        with subprocess.Popen(
            [*HOST, DLL, "editor"],
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            env=dict(os.environ, DGLAB_WAVE_FILE=str(path)),
            text=True,
        ) as proc:
            try:
                url, token = proc.stdout.readline().strip().split("#")
                assert "波形工作台" in urlopen(url, timeout=3).read().decode()
                api = url.replace("/waves", "/api/waves")

                def request(data=None, auth=True):
                    headers = {"Content-Type": "application/json", "X-Wave-Edit": "1"}
                    if auth:
                        headers["Authorization"] = "Bearer " + token
                    try:
                        with urlopen(
                            Request(
                                api,
                                json.dumps(data).encode() if data else None,
                                headers,
                                method="PUT" if data else "GET",
                            ),
                            timeout=5,
                        ) as r:
                            return json.load(r)
                    except HTTPError as e:
                        return e.code

                def read():
                    proc.stdin.write("read\n")
                    proc.stdin.flush()
                    return proc.stdout.readline().strip()

                def death(selection="user-cafe"):
                    proc.stdin.write("readDeath " + selection + "\n")
                    proc.stdin.flush()
                    return proc.stdout.readline().strip()

                assert death() == "- - -"
                assert request(auth=False) == 403
                initial = request()
                assert len(initial["base"]) == 76 and read() == "-"
                project = initial["projects"][0]
                assert project["name"] == "Stick Fight" and project["id"] == "game"
                assert (
                    len(project["events"]) == 10
                    and project["events"]["Shoot"] == "射击"
                )
                assert sum(k.startswith("game-") for k in initial["base"]) == 12
                data = initial["library"]
                data["items"] = initial["base"]
                data["sources"] = initial["sources"]
                data["bindings"]["Shoot"] = "game-Jump"
                new = request(data)
                assert isinstance(new, dict), new
                assert read() == "0C0C0C0C292E322C"
                assert request(data) == 409
                assert request(new)["revision"] != new["revision"]
                other = json.loads(path.read_text(encoding="utf8"))
                other["bindings"].clear()
                other["revision"] = "second"
                path.write_text(json.dumps(other), encoding="utf8")
                assert read() == "0F0F0F0F32323232"
                other["items"]["game-Shoot"]["raw"][0] = "0A0A0A0A00000000"
                assert request(other) == 422
                # SDK entries may come from a different client with no editable source.
                sdk = request()["library"]
                sdk["items"]["user-cafe"] = {
                    "label": {"cn": "静默", "en": "Silence"},
                    "raw": ["0a0f106400000000"],
                }
                sdk["bindings"] = {"Shoot.A": "user-cafe", "Shoot.B": "game-Jump"}
                assert isinstance(request(sdk), dict)
                assert read() == "0A0F106400000000"
                proc.stdin.write("readB\n")
                proc.stdin.flush()
                assert proc.stdout.readline().strip() == "0C0C0C0C292E322C"
                # A modified game template takes priority until restored.
                assert death().startswith("Silence ") and "0A0F1064" not in death()
                sdk = request()["library"]
                del sdk["items"]["game-Death"]
                sdk["sources"].pop("game-Death", None)
                sdk["items"]["user-cafe"]["label"]["en"] = "Renamed"
                sdk["items"]["user-cafe"]["raw"] = ["0A0F106464503C28"]
                sdk = request(sdk)
                assert death() == "Renamed 3:0A0F106432281E14 3:0A0F106464503C28"
                assert death("ovc-0,panther-1") == "Renamed - -"
                assert death("game-Jump").split()[1].endswith(":0C0C0C0C292E322C")
                sdk["bindings"]["Death.A"] = "game-Jump"
                sdk = request(sdk)
                assert death().split()[1].endswith(":0C0C0C0C292E322C")
                assert death().endswith(" 3:0A0F106464503C28")
                del sdk["bindings"]["Death.A"]
                sdk["items"]["user-cafe"]["raw"] *= 1200
                sdk = request(sdk)
                assert death().startswith("Renamed 2400:")
                sdk["items"]["user-cafe"]["raw"] = ["FFFFFFFFFFFFFFFF"]
                assert request(sdk) == 422
                assert death().startswith("Renamed 2400:")
                del sdk["items"]["user-cafe"]
                del sdk["bindings"]["Shoot.A"]
                assert isinstance(request(sdk), dict)
                assert death() == "- - -"
                print("Death picker refresh, bindings, scaling and duration cap OK", flush=True)
                print(
                    "Editor read / write / reload / conflict / all defaults OK",
                    flush=True,
                )
            finally:
                proc.stdin.close()
                proc.wait(8)


if __name__ == "__main__":
    subprocess.run(
        [
            Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe",
            "/nologo",
            *(
                [
                    "/noconfig",
                    "/nostdlib",
                    "/reference:"
                    + str(Path(GAME) / "StickFight_Data/Managed/mscorlib.dll"),
                ]
                if GAME
                else []
            ),
            "/out:obj\\LinkHost.exe",
            "tests\\LinkHost.cs",
        ],
        cwd=ROOT,
        check=True,
    )
    subprocess.run([*HOST, DLL, "resources"], cwd=ROOT, check=True)
    editor()
    for version in ("v4", "v3"):
        check(version, True, False, True)
    check("v4", True, True, True)
    for bundled in (False, True):
        for version in ("v3", "v4"):
            check(version, bundled, False)
    check("v4", True, True)
