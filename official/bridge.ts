// Local adapter for the Stick Fight Mod. The relay modules run unmodified.
// GPL-3.0. See upstream/LICENSE and README.md for sources and build instructions.
import { DglabSocket, DGLAB_SOCKET_VERSION } from "dglab-kit";

const env = Bun.env;
const version = env.DGLAB_PROTOCOL;
const token = env.DGLAB_HTTP_TOKEN;
const host = env.DGLAB_HOST;
const port = Number(env.PORT);
const httpPort = Number(env.DGLAB_API_PORT);
if (!token || !host || !port || !httpPort || !["v3", "v4"].includes(version!)) {
  throw new Error("Launch the official relay from the Mod");
}

const v4 = version === "v4";
env.PREFIX = "/";
env.LOG_LEVEL = "error";
if (v4) await import("./upstream/v4-server");
else await import("./upstream/v3-server");

type Device = {
  slotId: string;
  name: string;
  type: string;
  props?: {
    connectState?: string;
    intensityA?: number;
    intensityB?: number;
    intensity?: number;
    pressure?: number;
    channelAStatus?: boolean;
    channelBStatus?: boolean;
  };
  slotState?: Channel & {
    hasDevice?: boolean;
    channelA?: Channel;
    channelB?: Channel;
  };
};
type Channel = { intensityMax?: number; isMuted?: boolean };
type PulseQueue = { duration: number; count: number };
const emptyQueue = (): PulseQueue => ({ duration: 0, count: 0 });
type Target = {
  app: string;
  device: Device;
  binding: string;
  queues: [PulseQueue, PulseQueue];
};
const pulseGraceMs = 8000;
type Command = {
  channel: number;
  mode?: number;
  value?: number;
  pulse?: string[];
  immediate?: boolean;
};

let controller = "";
let lastAction: number | null = null;
let lastError = "";
let errorSeq = 0;
const clients = new Map<string, Map<string, Target>>();
const url = "ws://127.0.0.1:" + port + "/";
const newSdk = () =>
  v4
    ? new DglabSocket({
        version: DGLAB_SOCKET_VERSION.V4,
        url,
        responseTimeout: 5000,
      })
    : new DglabSocket({ version: DGLAB_SOCKET_VERSION.V3, url });
let sdk = newSdk();

function failure(error: unknown, operation = "Socket") {
  const name = error instanceof Error ? error.name : "";
  const message = error instanceof Error ? error.message : "";
  // Do not put arbitrary server messages (including pairing IDs) into game logs.
  const reason =
    name === "DGLAB-socket-response-timeout"
      ? "App response timeout"
      : name === "DGLAB-socket-v4-response"
        ? [
            "duplicate_request_id",
            "invalid_params",
            "slot_not_found",
            "invalid_operate",
            "method_not_found",
            "internal_error",
          ].includes(message)
          ? message
          : "App rejected task"
        : name === "DGLAB-socket-disconnected"
          ? "disconnected"
          : name === "DGLAB-socket-ping-timeout"
            ? "heartbeat timeout"
            : "operation failed";
  lastError = operation + ": " + reason;
  errorSeq++;
}

function sync(id: string, devices: Device[], force = false) {
  const old = clients.get(id);
  if (!old) return;
  const next = new Map<string, Target>();
  for (const device of devices) {
    if (
      !["COYOTE_020", "COYOTE_030", "OVC_1", "PANTHER_1", "BMTR_1"].includes(
        device.type,
      ) ||
      !device.slotId ||
      device.slotState?.hasDevice === false ||
      (device.props?.connectState && device.props.connectState !== "connected")
    )
      continue;
    const binding =
      (!force &&
        old.get(device.slotId)?.device.type === device.type &&
        old.get(device.slotId)?.binding) ||
      crypto.randomUUID();
    const previous = old.get(device.slotId);
    const queues: Target["queues"] =
      previous?.binding === binding
        ? previous.queues
        : [emptyQueue(), emptyQueue()];
    next.set(device.slotId, { app: id, device, binding, queues });
  }
  clients.set(id, next);
}

async function connect() {
  const current = sdk;
  current.on("client-attached", (id) => {
    clients.set(id, new Map());
    if (!v4) sync(id, [{ slotId: "v3", name: "Coyote", type: "COYOTE_030" }]);
  });
  current.on("client-disconnected", (id) => clients.delete(id));
  current.on("action", (action) => {
    if (Number.isInteger(action) && action >= 0 && action <= 9)
      lastAction = action;
  });
  current.on("devices", (devices, id) => {
    if (v4) sync(id, devices as Device[]);
  });
  current.on("frame", (raw) => {
    if (typeof raw !== "object" || !raw) return;
    const frame = raw as { type?: string; message?: string };
    if (v4 || frame.type !== "msg" || typeof frame.message !== "string") return;
    const match = /^strength-(\d{1,3})\+(\d{1,3})\+(\d{1,3})\+(\d{1,3})$/.exec(
      frame.message,
    );
    if (!match) return;
    const id = clients.keys().next().value;
    if (!id) return;
    const [, a, b, la, lb] = match.map(Number);
    sync(id, [
      {
        slotId: "v3",
        name: "Coyote",
        type: "COYOTE_030",
        props: { intensityA: a, intensityB: b },
        slotState: {
          channelA: { intensityMax: la },
          channelB: { intensityMax: lb },
        },
      },
    ]);
  });
  current.on("error", (error) => failure(error));
  current.on("close", () => {
    if (current !== sdk) return;
    clients.clear();
    controller = "";
    lastAction = null;
    sdk = newSdk();
    setTimeout(() => connect().catch(() => process.exit(1)), 500);
  });
  const result = await current.connect();
  if (current === sdk) controller = result.targetId;
}

function channels(d: Device) {
  if (d.type === "PANTHER_1") return 1;
  if (d.type === "OVC_1")
    return (
      (d.props?.channelAStatus === false ? 0 : 1) |
      (d.props?.channelBStatus === false ? 0 : 2)
    );
  return d.type === "BMTR_1" ? 0 : 3;
}

function mutedMask(d: Device) {
  const state = d.slotState;
  const a =
    state?.channelA?.isMuted || (d.type === "PANTHER_1" && state?.isMuted);
  return channels(d) & ((a ? 1 : 0) | (state?.channelB?.isMuted ? 2 : 0));
}

class Rejected extends Error {
  constructor(
    code: string,
    readonly status = 422,
  ) {
    super(code);
  }
}

function rejection(code: string, status: number) {
  return Response.json(
    { detail: code },
    { status, headers: { "X-DGLAB-Error": code } },
  );
}

function info(targets: Target[], index: number) {
  const item = targets[index];
  const d = item?.device;
  const app = item?.app ?? clients.keys().next().value ?? "";
  const sensor = Array.from(clients.get(app)?.values() ?? []).find(
    (t) => t.device.type === "BMTR_1",
  );
  const panther = d?.type === "PANTHER_1";
  const base = "ws://" + host + ":" + port + "/";
  const qrCode = !controller
    ? ""
    : v4
      ? "https://dungeon-lab.cn/s/?v=1&action=socket&url=" +
        encodeURIComponent(base + "?tid=" + controller)
      : "https://www.dungeon-lab.com/app-download.php#DGLAB-SOCKET#" +
        encodeURIComponent(base + controller);
  return {
    protocol: version,
    clientId: controller,
    targetId: app,
    sensorPressure: sensor?.device.props?.pressure,
    deviceType: d?.type,
    channelMask: d ? channels(d) : 0,
    mutedMask: d ? mutedMask(d) : 0,
    bindingId: item?.binding ?? "",
    deviceName: d?.name ?? "",
    deviceCount: targets.length,
    qrCode,
    strengthA: panther ? d?.props?.intensity : d?.props?.intensityA,
    strengthB: d?.props?.intensityB,
    strengthLimitA:
      (panther ? d?.slotState?.intensityMax : undefined) ??
      d?.slotState?.channelA?.intensityMax,
    strengthLimitB: d?.slotState?.channelB?.intensityMax,
    lastAction,
    lastError,
    errorSeq,
  };
}

function operate(target: Target, kind: string, cmd: Command) {
  const { app, device: d } = target;
  const { channel, mode, value, pulse } = cmd;
  if (channel !== 1 && channel !== 2) throw new Rejected("channel");
  const panther = d.type === "PANTHER_1";
  if (
    d.type === "BMTR_1" ||
    (panther && (channel !== 1 || (value ?? 0) % 10 !== 0))
  )
    throw new Rejected("device");
  if (
    (kind === "pulse" || (kind === "strength" && mode === 1)) &&
    !(channels(d) & channel)
  )
    throw new Rejected("channel_unavailable");
  const ch = channel === 1 ? 0 : 1;
  const letter = ch === 0 ? "A" : "B";
  const binding = target.binding;
  const active = () => clients.get(app)?.get(d.slotId)?.binding === binding;
  const state = ch
    ? d.slotState?.channelB
    : (d.slotState?.channelA ?? (panther ? d.slotState : undefined));
  const strength = panther
    ? d.props?.intensity
    : ch
      ? d.props?.intensityB
      : d.props?.intensityA;
  if (
    (kind === "pulse" ||
      (kind === "strength" && mode !== 0 && (value ?? 0) > 0)) &&
    mutedMask(d) & channel
  )
    throw new Rejected("channel_muted", 409);
  if (kind === "pulse") {
    if (!Array.isArray(pulse) || !pulse.length || pulse.length > 3000)
      throw new Rejected("pulse_length");
    for (const frame of pulse) {
      if (typeof frame !== "string" || !/^[a-fA-F0-9]{16}$/.test(frame))
        throw new Rejected("pulse_format");
      const bytes = Buffer.from(frame, "hex");
      for (let i = 0; i < 4; i++) {
        if (bytes[i] < 10 || bytes[i] > 240)
          throw new Rejected("frequency_range");
        if (bytes[i + 4] > 100) throw new Rejected("amplitude_range");
      }
    }
    if ("sendPulse" in sdk && "resetIntensity" in sdk) {
      // V4 acknowledges completion, not enqueueing. Only tasks already ahead on
      // this device/channel count; later submissions never extend earlier deadlines.
      const immediate = cmd.immediate === true;
      const queue = immediate ? emptyQueue() : target.queues[ch];
      if (queue.count >= 128) throw new Rejected("queue_full", 429);
      const duration = pulse.length * 100;
      const ahead = queue.duration;
      const timeout = pulseGraceMs + Math.ceil((ahead + duration) * 1.1);
      const result = sdk.sendPulse(app, d.slotId, ch, duration, pulse, {
        immediate,
        timeout,
      });
      target.queues[ch] = queue;
      queue.duration += duration;
      queue.count++;
      result
        .catch((error) => {
          if (active() && target.queues[ch] === queue)
            failure(
              error,
              letter +
                " pulse " +
                duration +
                "ms + queue " +
                ahead +
                "ms (wait " +
                timeout +
                "ms)",
            );
        })
        .finally(() => {
          queue.duration -= duration;
          queue.count--;
        });
    } else {
      // V3 sendPulse(time) loops to whole seconds. Preserve individual 100 ms game frames.
      if (cmd.immediate) sdk.clearPulse(channel);
      for (let i = 0; i < pulse.length; i += 100)
        sdk.send({
          type: "msg",
          message:
            "pulse-" +
            (ch ? "B" : "A") +
            ":" +
            JSON.stringify(pulse.slice(i, i + 100)),
        });
    }
    return;
  }
  if (kind === "clear") {
    if ("resetIntensity" in sdk) {
      sdk.clearPulse(app, d.slotId, ch).catch((error) => {
        if (active()) failure(error, letter + " clear");
      });
      target.queues[ch] = emptyQueue();
    } else sdk.clearPulse(channel);
    return;
  }
  if (
    kind !== "strength" ||
    typeof value !== "number" ||
    !Number.isInteger(value) ||
    value < 0 ||
    value > 200 ||
    ![0, 1, 2].includes(mode!)
  )
    throw new Rejected("strength");
  if (
    mode !== 0 &&
    value > 0 &&
    (typeof state?.intensityMax !== "number" ||
      (mode === 1 ? (strength ?? Infinity) + value : value) >
        state.intensityMax)
  )
    throw new Rejected("limit");
  if ("resetIntensity" in sdk) {
    if (mode === 2 && value !== 0) throw new Rejected("reset_only");
    const promise =
      mode === 2
        ? sdk.resetIntensity(app, d.slotId, ch)
        : mode === 1
          ? sdk.addIntensity(app, d.slotId, ch, value)
          : sdk.reduceStrength(app, d.slotId, ch, value);
    promise.catch((error) => {
      if (active()) failure(error, letter + " strength");
    });
  } else if (mode === 2) sdk.setStrength(channel, value);
  else if (value) sdk.addStrength(channel, mode === 1 ? value : -value);
}

await connect();
let contact = Date.now();
Bun.serve({
  hostname: "127.0.0.1",
  port: httpPort,
  maxRequestBodySize: 128 * 1024,
  async fetch(request) {
    if (request.headers.get("authorization") !== "Bearer " + token)
      return new Response(null, { status: 403 });
    contact = Date.now();
    const { pathname, searchParams: q } = new URL(request.url);
    const list = Array.from(clients.values()).flatMap((map) =>
      Array.from(map.values()).filter((t) => t.device.type !== "BMTR_1"),
    );
    if (pathname === "/dungeon_lab_temp_client_info")
      return Response.json(info(list, Number(q.get("index"))));
    if (request.method !== "POST") return new Response(null, { status: 405 });
    try {
      if (
        pathname === "/dungeon_lab_devices/refresh" &&
        "requestDevices" in sdk
      ) {
        const id = q.get("targetId")!;
        if (!clients.has(id)) throw new Rejected("target");
        const { devices } = await sdk.requestDevices(id);
        sync(id, devices as Device[], true);
        return Response.json({ sent: true });
      }
      const target = list.find((item) => item.binding === q.get("bindingId"));
      if (!target) return rejection("expired_binding", 409);
      if (pathname === "/dungeon_lab_stop") {
        target.binding = crypto.randomUUID();
        const outputs = target.device.type === "PANTHER_1" ? [1] : [1, 2];
        for (const channel of outputs) operate(target, "clear", { channel });
        for (const channel of outputs)
          operate(target, "strength", { channel, mode: 2, value: 0 });
      } else {
        const match = /^\/dungeon_lab_(pulse|clear|strength)_message$/.exec(
          pathname,
        );
        if (!match) return new Response(null, { status: 404 });
        const command = (await request
          .json()
          .catch(() => null)) as Command | null;
        if (!command || typeof command !== "object")
          throw new Rejected("invalid_json");
        const active = clients.get(target.app)?.get(target.device.slotId);
        if (!active || active.binding !== q.get("bindingId"))
          return rejection("expired_binding", 409);
        operate(active, match[1], command);
      }
      return Response.json({ sent: true });
    } catch (error) {
      if (error instanceof Rejected)
        return rejection(error.message, error.status);
      return rejection("sdk_error", 502);
    }
  },
});

// Windows parent owns the write end. Also exit if a frozen parent stops polling.
setInterval(() => {
  if (Date.now() - contact > 30000) process.exit(0);
}, 2000);
for await (const _ of Bun.stdin.stream()) break;
process.exit(0);
