using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace StickPluginsDgLab
{
    public sealed partial class Plugin
    {
        private ILink link;
        private LinkInfo info = new LinkInfo();
        private int index, generation;
        private bool polling, stopping, starting;
        private ArmedChannels channels;
        private bool armed { get { return channels != null; } }
        // The switch is user-owned. Losing transport readiness never grants a new binding.
        private bool readFailed;
        private bool SameTarget { get { return armed && channels.Matches(info.Binding, info.App, info.DeviceType); } }
        private bool ReadyToSend { get { return !readFailed && SameTarget && link != null && !stopping; } }
        private readonly PulseBudget pulseBudget = new PulseBudget();
        private readonly System.Diagnostics.Stopwatch sendClock = System.Diagnostics.Stopwatch.StartNew();
        private readonly float[] queueNotice = new float[2];
        private int startTicket;
        private string pairEndpoint="";
        private float nextPoll;
        private readonly Queue<Action> work = new Queue<Action>();
        private bool busy;
        private string Protocol { get { return protocolConfig.Value == "v3" ? "v3" : "v4"; } }

        private void StartServer()
        {
            if (link != null || starting) return;
            try
            {
                string mode = modeConfig.Value;
                if (mode == "Direct")
                    link = new DirectLink(directHostConfig.Value, servicePortConfig.Value, Protocol);
                else if (mode == "External")
                    link = new HttpLink(BaseUrl, Protocol, null);
                else
                {
                    if (mode != "Official" && mode != "Bundled") throw new InvalidOperationException("Choose a mode");
                    string directory = serverDirConfig.Value, protocol = Protocol, host = directHostConfig.Value;
                    int port = servicePortConfig.Value, ticket = ++startTicket;
                    starting = true;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        ManagedRelay relay = null;
                        string failure = null;
                        try { relay = new ManagedRelay(directory, port, protocol, host, mode == "Official"); }
                        catch (Exception ex) { failure = ex.Message; }
                        EnqueueMainThread(delegate
                        {
                            // Spawn only on the main thread after preparation, never after cancellation or quit.
                            if (ticket != startTicket) return;
                            starting = false;
                            try
                            {
                                if (failure != null) throw new InvalidOperationException(failure);
                                relay.Start();
                                link = new HttpLink("http://127.0.0.1:" + relay.ApiPort, protocol, relay);
                                nextPoll = Time.unscaledTime + 0.4f;
                            }
                            catch (Exception ex)
                            {
                                if (relay != null) relay.Dispose();
                                status = "Start failed: " + ex.Message;
                                AddLog(status);
                            }
                        });
                    });
                }
                status = Tr("正在启动 ", "Starting ") + mode;
                nextPoll = 0;
            }
            catch (Exception ex) { status = "Start failed: " + ex.Message; AddLog(status); }
        }

        private void StopServer()
        {
            ++startTicket;
            if (starting)
            {
                starting = false;
                status = "Start cancelled";
            }
            var old = link;
            if (old == null) return;
            link = null;
            bool shouldStop = SameTarget;
            if (stopping) stopFinished.WaitOne(1600, false);
            CancelOutput();
            if (shouldStop && !string.IsNullOrEmpty(info.Binding))
            {
                try { old.StopOutput(info.Binding); }
                catch (Exception ex) { AddLog("Stop unconfirmed: " + ex.Message); }
            }
            try { old.Dispose(); }
            catch (Exception ex) { AddLog("Shutdown: " + ex.Message); }
            index = 0;
            readFailed = polling = stopping = false;
            info = new LinkInfo();
            pairEndpoint="";
            if (qrTexture != null) Destroy(qrTexture);
            qrTexture = null;
            status = Tr("已断开连接","Disconnected");
        }

        private void Poll()
        {
            if (polling || stopping) return;
            polling = true;
            nextPoll = Time.unscaledTime + 0.5f;
            var source = link;
            int selected = index, epoch = generation;
            string previous = info.Url;
            bool legacy = Protocol == "v3" && legacyV3Qr.Value;
            ThreadPool.QueueUserWorkItem(delegate
            {
                LinkInfo result;
                bool failed = false;
                byte[] png = null;
                try
                {
                    result = source.Read(selected);
                    if (legacy && !string.IsNullOrEmpty(result.Url)) result.Url = Uri.UnescapeDataString(result.Url);
                    if (!string.IsNullOrEmpty(result.Url) && result.Url != previous) png = Assets.Qr(result.Url);
                }
                catch (Exception ex) { failed = true; result = new LinkInfo { Error = ex.Message }; }
                EnqueueMainThread(delegate
                {
                    if (source != link) return;
                    polling = false;
                    if (selected != index || epoch != generation) return;
                    if (failed)
                    {
                        // Keep the last known binding for F9. Never route events on stale state.
                        status = Tr("连接中断，正在重试", "Link unavailable, retrying");
                        if (!readFailed)
                        {
                            DropWork();
                            AddLog(status + " / " + result.Error);
                        }
                        readFailed = true;
                        return;
                    }
                    readFailed = false;
                    if (result.Binding != info.Binding || result.Mask != info.Mask ||
                        result.DeviceType != info.DeviceType || result.App != info.App)
                        DropWork();
                    if (result.Binding != "" && (info.MutedMask != result.MutedMask ||
                        (info.Binding != result.Binding && result.MutedMask != 0)))
                    {
                        string muted = result.MutedMask == 3 ? "A+B" : result.MutedMask == 1 ? "A" : "B";
                        AddLog(result.MutedMask == 0 ? Tr("App 已解除静音", "App unmuted") :
                            Tr("App 已静音 ", "Muted in App: ") + muted);
                    }
                    if (armed && channels.Matches(result.Binding, result.App, result.DeviceType))
                        channels.Restrict(result.Playable);
                    if (result.Count <= index) index = 0;
                    if (info.App!=result.App)
                        AddLog(string.IsNullOrEmpty(result.App) ? "App disconnected" : "App connected");
                    if (info.Binding!=result.Binding && !string.IsNullOrEmpty(result.Binding))
                        AddLog("Device ready: "+result.DeviceType);
                    if (!string.IsNullOrEmpty(result.Error) && info.Error!=result.Error)
                        AddLog("Connection "+modeConfig.Value+" TCP "+servicePortConfig.Value+": "+result.Error);
                    if (info.Url != result.Url)
                    {
                        pairEndpoint=LinkInfo.Endpoint(result.Url);
                        if (pairEndpoint!="") AddLog(modeConfig.Value+" "+Protocol+" QR endpoint "+pairEndpoint);
                        if (qrTexture != null) Destroy(qrTexture);
                        qrTexture = null;
                        if (png != null)
                        {
                            var tex = new Texture2D(2, 2);
                            if (tex.LoadImage(png)) { tex.filterMode = FilterMode.Point; qrTexture = tex; }
                            else Destroy(tex);
                        }
                    }
                    info = result;
                    // An operation result is distinct from a failed transport read.
                    // Do not retry the operation, reset strength or disarm on a missing receipt.
                    if (!string.IsNullOrEmpty(info.Error)) Note(info.Error);
                    if (armed)
                    {
                        if (!SameTarget)
                            status = string.IsNullOrEmpty(info.Binding) ? Tr("等待设备连接", "Waiting for device") :
                                Tr("绑定已变化，请核对设备并确认", "Binding changed. Confirm device.");
                        else if (channels.Mask == 0)
                            status = info.Playable == 0 ? Tr("无可用通道", "No active channel") :
                                Tr("请确认可用通道", "Confirm available channels");
                        else status = Tr("输出已启用   ", "Output enabled   ") + info.Name;
                    }
                    else if (!stopping)
                        status = !string.IsNullOrEmpty(info.Binding) && info.Mask != 0 && info.Playable == 0 ?
                            Tr("App 已静音全部通道", "All channels muted in App") :
                            !string.IsNullOrEmpty(info.Binding) ? Tr("请先检查 App 上限，再启用输出","Ready. Check App limits before enabling.") :
                            !string.IsNullOrEmpty(info.App) ? Tr("已扫码，等待输出设备连接","Waiting for output device") : Tr("等待 App 扫码","Waiting for App scan");
                });
            });
        }

        private void CancelOutput()
        {
            channels = null;
            DropWork();
        }

        private void DropWork()
        {
            nextShot = 0;
            Interlocked.Increment(ref generation);
            lock (work) work.Clear();
        }

        private readonly ManualResetEvent stopFinished = new ManualResetEvent(true);

        private void EmergencyStop()
        {
            string binding = armed ? channels.Binding : info.Binding;
            CancelOutput();
            if (stopping || link == null || string.IsNullOrEmpty(binding)) return;
            stopping = true;
            stopFinished.Reset();
            status = Tr("正在停止输出","Stopping output");
            var source = link;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string message = "Stop sent";
                try { source.StopOutput(binding); }
                catch (Exception ex) { message = "Stop unconfirmed. Stop in App. " + ex.Message; }
                finally { stopFinished.Set(); }
                EnqueueMainThread(delegate
                {
                    if (source != link) return;
                    stopping = false;
                    info.Binding = "";
                    nextPoll = 0;
                    status = message;
                    Note(message);
                    AddLog(message);
                });
            });
        }

        private void Adjust(int channel,int mode,int value)
        {
            int limit=channel==1?info.LimitA:info.LimitB, current=channel==1?info.A:info.B;
            if (!ReadyToSend || !info.Available(channel) || (value > 0 && mode != 0 && !channels.Allows(channel))) return;
            if (value>0 && mode!=0 && (limit<value || (mode==1 && (current<0 || current+value>limit))))
            {
                Note(Tr("请在 App 检查当前强度和上限","Check current intensity and limit in App"));
                return;
            }
            QueueChannels(ch => ch==channel ? new Output { Channel=ch,Mode=mode,Value=value } : null,false);
        }

        private void ClearOutput() { QueueChannels(Output.ClearChannel,true); }

        private void QueuePulse(string[] a,string[] b,bool priority)
        {
            QueueChannels(ch => {
                var frames=ch==1?a:b;
                return frames==null?null:new Output{Channel=ch,Frames=frames,Immediate=priority};
            },priority);
        }

        // Capture routing and scaling before enqueuing. Background jobs never read Unity settings.
        private void QueueChannels(Func<int,Output> create, bool priority)
        {
            if (!ReadyToSend) return;
            var allowed = channels;
            bool limited = Protocol == "v4" && modeConfig.Value != "Direct";
            var outputs=new[]{create(1),info.Single ? null : create(2)};
            if(outputs[0]==null && outputs[1]==null)return;
            int epoch = generation;
            string binding = info.Binding;
            var source = link;
            var deadline = DateTime.UtcNow.AddMilliseconds(500);
            lock (work)
            {
                if (priority) work.Clear();
                if (work.Count >= 8) return;
                work.Enqueue(delegate
                {
                    if (DateTime.UtcNow > deadline) return;
                    Output current = null;
                    try
                    {
                        foreach (var output in outputs)
                        {
                            if (epoch != Thread.VolatileRead(ref generation)) return;
                            if (output == null) continue;
                            current = output;
                            int skipped = output.Channel;
                            try
                            {
                                if (limited && output.Frames != null && !pulseBudget.Take(sendClock.ElapsedMilliseconds, output.Immediate))
                                    throw new PulseQueueFullException();
                                if (output.TrySend(source, binding, allowed)) continue;
                            }
                            catch (PulseQueueFullException)
                            {
                                EnqueueMainThread(delegate
                                {
                                    if (epoch != generation || Time.unscaledTime < queueNotice[skipped-1]) return;
                                    queueNotice[skipped-1] = Time.unscaledTime + 2;
                                    AddLog((skipped == 1 ? "A" : "B") + Tr(" 队列已满或达到发送频率上限，跳过本次波形", " queue or rate limit, skipped pulse"));
                                });
                                continue;
                            }
                            EnqueueMainThread(delegate
                            {
                                if (epoch != generation) return;
                                AddLog((skipped == 1 ? "A" : "B") + Tr(" 已静音，跳过输出", " muted, skipped"));
                                nextPoll = 0;
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        string detail = current.Description + " / " + ex.Message;
                        EnqueueMainThread(delegate
                        {
                            if (epoch != generation) return;
                            // Stop using stale state, then recheck the same binding. Never retry a send.
                            DropWork();
                            readFailed = true;
                            nextPoll = 0;
                            status = Tr("正在核对连接", "Checking connection");
                            AddLog(Tr("本次发送失败 ", "Send failed ") + detail);
                            Note(detail);
                        });
                    }
                });
                if (busy) return;
                busy = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                while (true)
                {
                    Action job;
                    lock (work)
                    {
                        if (work.Count == 0) { busy = false; return; }
                        job = work.Dequeue();
                    }
                    job();
                }
            });
        }
    }
}
