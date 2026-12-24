using BepInEx.Configuration;
using UnityEngine;

namespace StickPluginsDgLab
{
    public sealed partial class Plugin
    {
        private static readonly string[] DeathPrefixes = { "preset-", "ovc-", "panther-" };
        private readonly ConfigEntry<string>[] deathSelections = new ConfigEntry<string>[3];
        private readonly ConfigEntry<int>[] deathCounts = new ConfigEntry<int>[3];
        private bool editingDeath;
        private int deathTab, deathPage, deathDeviceTab, lastDeathDevice = -1;
        private string newestWave;
        private const int PageSize = 8;

        private int DeathDevice { get { return info.Single ? 2 : info.DeviceType == "OVC_1" ? 1 : 0; } }

        private void BindDeathSettings()
        {
            randomDeathPresetConfig = Config.Bind("Events", "RandomDeathPreset", true,
                "Randomize death waves unless a channel has a fixed binding or a modified death template.");
            string[] keys = { "Coyote", "OVC", "Panther" };
            for (int i = 0; i < keys.Length; i++)
            {
                deathSelections[i] = Config.Bind("Death", keys[i] + "Pool", DeathPool.Default,
                    "official = all device presets, or comma-separated wave IDs. Empty skips random output.");
                deathCounts[i] = Config.Bind("Death", keys[i] + "Count", 2,
                    new ConfigDescription("Draws per death with replacement. At most 300 seconds total.",
                        new AcceptableValueRange<int>(1, DeathPool.MaxDraws)));
            }
        }

        private DeathPool PoolFor(int device)
        {
            return waves.Death(DeathPrefixes[device], deathSelections[device].Value);
        }

        private string DeviceLabel(int device)
        {
            return device == 2 ? Tr("豹走棒", "Leoprage Wand") : device == 1 ? Tr("负鼠", "Opossum") : Tr("郊狼", "Coyote");
        }

        private string WaveLabel(DeathWave wave)
        {
            return Tr(wave.Chinese, wave.English).Replace('\n', ' ').Replace('\r', ' ');
        }

        private void DrawDeathSettings()
        {
            GUILayout.BeginVertical(card);
            Toggle(randomDeathPresetConfig, Tr("死亡时随机抽取波形", "Random death waves"));
            if (lastDeathDevice != DeathDevice || !editingDeath)
            {
                lastDeathDevice = deathDeviceTab = DeathDevice;
                deathPage = 0;
            }
            if (randomDeathPresetConfig.Value)
            {
                if (editingDeath)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(Tr("编辑波形库", "Edit pool"), label, GUILayout.Width(100), GUILayout.Height(30));
                    for (int i = 0; i < DeathPrefixes.Length; i++)
                        if (Btn(DeviceLabel(i), i == deathDeviceTab ? active : button, 122))
                        {
                            deathDeviceTab = i;
                            deathPage = 0;
                        }
                    GUILayout.EndHorizontal();
                }
                int device = deathDeviceTab;
                var pool = PoolFor(device);
                var count = deathCounts[device];
                GUILayout.BeginHorizontal();
                GUILayout.Label(DeviceLabel(device) + Tr("  ·  候选 ", "  ·  Pool ") + pool.Count, section,
                    GUILayout.Width(186), GUILayout.Height(30));
                if (Btn("-", button, 34)) count.Value = Mathf.Max(1, count.Value - 1);
                GUILayout.Label(Tr("每次 ", "Draw ") + count.Value + Tr(" 段", ""), label, GUILayout.Width(86), GUILayout.Height(30));
                if (Btn("+", button, 34)) count.Value = Mathf.Min(DeathPool.MaxDraws, count.Value + 1);
                if (Btn(editingDeath ? Tr("收起", "Close") : Tr("编辑候选库", "Edit pool"), button, 116))
                    editingDeath = !editingDeath;
                GUILayout.EndHorizontal();
                if (pool.FixedA != null)
                    GUILayout.Label(Tr("A 优先使用固定波形  ", "A uses fixed wave  ") + WaveLabel(pool.FixedA), muted);
                if (device != 2 && pool.FixedB != null)
                    GUILayout.Label(Tr("B 优先使用固定波形  ", "B uses fixed wave  ") + WaveLabel(pool.FixedB), muted);
                if (pool.Count == 0)
                    GUILayout.Label(Tr("候选库为空，跳过随机输出", "Empty pool. Random output will be skipped."), section);
                if (editingDeath) DrawDeathPicker(device, pool);
            }
            GUILayout.EndVertical();
        }

        private void DrawDeathPicker(int device, DeathPool pool)
        {
            var setting = deathSelections[device];
            string target = string.IsNullOrEmpty(info.Binding) ? Tr("离线编辑", "Offline") :
                Tr("当前设备  ", "Connected  ") + DeviceLabel(DeathDevice);
            GUILayout.Label(target + Tr("    /    可重复抽取，最多 300 秒。", "    /    Repeats allowed, 300 s max."), muted);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < pool.Groups.Length; i++)
            {
                var group = pool.Groups[i];
                int selected = 0;
                foreach (var wave in group) if (pool.Contains(wave)) selected++;
                string title = i == 0 ? Tr("设备预设", "Presets") : i == 1 ? Tr("我的波形", "My waves") : Tr("游戏模板", "Game");
                if (Btn(title + "  " + selected + "/" + group.Count, i == deathTab ? active : button, 155))
                {
                    deathTab = i;
                    deathPage = 0;
                }
            }
            GUILayout.EndHorizontal();
            var choices = pool.Groups[deathTab];
            // The workbench appends new IDs. Keep the newest saves on the first page.
            if (deathTab == 1)
            {
                string latest = choices.Count == 0 ? null : choices[0].Id;
                if (newestWave != latest) deathPage = 0;
                newestWave = latest;
            }
            int pages = Mathf.Max(1, (choices.Count + PageSize - 1) / PageSize);
            deathPage = Mathf.Clamp(deathPage, 0, pages - 1);
            int start = deathPage * PageSize;
            int end = Mathf.Min(start + PageSize, choices.Count);
            if (choices.Count == 0)
                GUILayout.Label(Tr("在工作台保存新波形后会自动出现在这里。", "Save a new wave in the editor to see it here."), muted);
            for (int i = start; i < end; i++)
            {
                if (i % 2 == 0) GUILayout.BeginHorizontal();
                var wave = choices[i];
                bool on = pool.Contains(wave);
                string caption = (on ? "[+]  " : "[  ]  ") + WaveLabel(wave) + "   " + (wave.Length / 10f).ToString("0.0") + " s";
                var content = new GUIContent(caption, WaveLabel(wave) + "   /   " + wave.Id);
                if (GUILayout.Button(content, on ? active : button, GUILayout.Width(235), GUILayout.Height(30)))
                    setting.Value = pool.Change(deathTab, wave, !on);
                if (i % 2 == 1 || i + 1 == end) GUILayout.EndHorizontal();
            }
            if (choices.Count > 0)
                GUILayout.Label(string.IsNullOrEmpty(GUI.tooltip)
                    ? Tr("高亮项参与抽取。悬停查看名称和编号。", "Highlighted waves are in the pool. Hover to see name and ID.")
                    : GUI.tooltip, muted, GUILayout.Height(22));
            GUILayout.BeginHorizontal();
            GUI.enabled = deathPage > 0;
            if (Btn("<", button, 36)) deathPage--;
            GUILayout.Label((deathPage + 1) + " / " + pages, label, GUILayout.Width(62), GUILayout.Height(30));
            GUI.enabled = deathPage + 1 < pages;
            if (Btn(">", button, 36)) deathPage++;
            GUI.enabled = choices.Count > 0;
            if (Btn(Tr("本类全选", "Select all"), button, 94)) setting.Value = pool.Change(deathTab, null, true);
            if (Btn(Tr("本类清空", "Clear tab"), button, 94)) setting.Value = pool.Change(deathTab, null, false);
            GUI.enabled = true;
            if (Btn(Tr("还原默认", "Reset pool"), button, 108))
            {
                setting.Value = DeathPool.Default;
                deathCounts[device].Value = 2;
                deathTab = deathPage = 0;
            }
            GUILayout.EndHorizontal();
        }
    }
}
