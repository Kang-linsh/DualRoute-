using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

class Link
{
    public int index;
    public string name, id, gw, ip, desc;
    public bool wifi;
    public override string ToString()
    {
        return name + "   ·   " + desc + "   [" + index + "]";
    }

    public static List<Link> Read()
    {
        var list = new List<Link>();
        foreach (var a in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (a.OperationalStatus != OperationalStatus.Up || (a.NetworkInterfaceType != NetworkInterfaceType.Ethernet && a.NetworkInterfaceType != NetworkInterfaceType.Wireless80211))
                    continue;
                var p = a.GetIPProperties();
                var g = p.GatewayAddresses.Select(x => x.Address).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork && !x.Equals(IPAddress.Any));
                var u = p.UnicastAddresses.Select(x => x.Address).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork && !x.ToString().StartsWith("169.254."));
                if (g != null && u != null)
                    list.Add(new Link { name = a.Name, id = a.Id, desc = a.Description, ip = u.ToString(), gw = g.ToString(), index = p.GetIPv4Properties().Index, wifi = a.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 });
            }
            catch (NetworkInformationException)
            {
            }
        }

        return list;
    }

    public bool Same(Link x)
    {
        return x.id == id && x.index == index && x.gw == gw && x.ip == ip;
    }
}

// Windows MIB_IPFORWARD_ROW2 layout for x64. Only IPv4 fields are accessed.
[StructLayout(LayoutKind.Explicit, Size = 104)]
struct Row
{
    [FieldOffset(0)]
    public ulong luid;
    [FieldOffset(8)]
    public int idx;
    [FieldOffset(12)]
    public ushort af;
    [FieldOffset(16)]
    public uint dest;
    [FieldOffset(40)]
    public byte bits;
    [FieldOffset(44)]
    public ushort family;
    [FieldOffset(48)]
    public uint hop;
    [FieldOffset(72)]
    public byte site;
    [FieldOffset(76)]
    public uint valid;
    [FieldOffset(80)]
    public uint preferred;
    [FieldOffset(84)]
    public uint metric;
    [FieldOffset(88)]
    public uint proto;
    [FieldOffset(95)]
    public byte immortal;
    public static uint IP(string ip)
    {
        return BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0);
    }

    public static Row Make(Link l, string ip, byte bits)
    {
        Row r;
        Native.InitializeIpForwardEntry(out r);
        r.idx = l.index;
        r.af = r.family = 2;
        r.dest = IP(ip);
        r.hop = IP(l.gw);
        r.bits = bits;
        r.site = 0;
        r.valid = r.preferred = 120;
        r.metric = 17;
        r.proto = 3;
        r.immortal = 0;
        return r;
    }

    public string Key()
    {
        return new IPAddress(BitConverter.GetBytes(dest)) + "/" + bits;
    }
}

class Native
{
    const string lib = "iphlpapi.dll";
    [DllImport(lib)]
    public static extern void InitializeIpForwardEntry(out Row r);
    [DllImport(lib)]
    static extern int GetIpForwardTable2(ushort af, out IntPtr table);
    [DllImport(lib)]
    static extern void FreeMibTable(IntPtr table);
    [DllImport(lib)]
    static extern int CreateIpForwardEntry2(ref Row r);
    [DllImport(lib)]
    static extern int DeleteIpForwardEntry2(ref Row r);
    [DllImport(lib)]
    internal static extern int GetIpForwardEntry2(ref Row r);
    [DllImport(lib)]
    static extern int SetIpForwardEntry2(ref Row r);
    [DllImport(lib)]
    static extern int GetBestInterface(uint ip, out int idx);
    static void Check(int n)
    {
        if (n != 0)
            throw new Win32Exception(n);
    }

    public static List<Row> Table()
    {
        IntPtr t;
        Check(GetIpForwardTable2(2, out t));
        var list = new List<Row>();
        try
        {
            for (int i = 0; i < Marshal.ReadInt32(t); i++)
                list.Add((Row)Marshal.PtrToStructure(IntPtr.Add(t, 8 + i * 104), typeof(Row)));
        }
        finally
        {
            FreeMibTable(t);
        }

        return list;
    }

    public static List<Row> Active()
    {
        var ids = new HashSet<int>();
        foreach (var a in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (a.OperationalStatus == OperationalStatus.Up && a.Supports(NetworkInterfaceComponent.IPv4))
                ids.Add(a.GetIPProperties().GetIPv4Properties().Index);
        }

        return Table().Where(r => ids.Contains(r.idx)).ToList();
    }

    public static int Best(uint ip)
    {
        int i;
        Check(GetBestInterface(ip, out i));
        return i;
    }

    public virtual void Add(Row r)
    {
        Check(CreateIpForwardEntry2(ref r));
    }

    public virtual void Update(Row r, bool remove)
    {
        int n = GetIpForwardEntry2(ref r);
        if (remove && (n == 1168 || n == 2))
            return;
        Check(n);
        if (r.metric != 17 || r.proto != 3)
        {
            if (remove)
                return;
            throw new Exception("路由已被其他程序更改");
        }

        if (remove)
            Check(DeleteIpForwardEntry2(ref r));
        else
        {
            if (r.immortal != 0 || r.valid > 120)
                throw new Exception("系统未接受临时有效期");
            r.valid = r.preferred = 120;
            Check(SetIpForwardEntry2(ref r));
        }
    }
}

class Session
{
    public Native api = new Native();
    public List<Row> mine = new List<Row>();
    public static List<Row> Plan(Link c, Link m, string[] ips, List<Row> old)
    {
        if (c.index == m.index || c.gw == m.gw)
            throw new Exception("两张网卡及其网关需不同，请检查连接。");
        if (old.Any(r => r.bits == 1))
            throw new Exception("已有 /1 分流路由，可能由 VPN 管理，未更改。");
        if (old.Any(r => r.bits == 0 && r.idx != c.index && r.idx != m.index))
            throw new Exception("存在第三条默认网络连接，请检查 VPN 或其他网卡。");
        var rows = new List<Row>();
        foreach (string ip in ips.Distinct())
        {
            var r = Row.Make(c, ip, 32);
            if (ip == m.gw || ip == c.gw || old.Any(x => x.bits == 32 && x.dest == r.dest))
                throw new Exception(ip + " 已有主机路由或属于网关，请检查。");
            rows.Add(r);
        }

        if (rows.Count == 0)
            throw new Exception("请添加公司网站。");
        // Two temporary /1 routes leave existing default routes untouched.
        rows.Add(Row.Make(m, "0.0.0.0", 1));
        rows.Add(Row.Make(m, "128.0.0.0", 1));
        return rows;
    }

    public void Start(List<Row> plan)
    {
        try
        {
            foreach (var r in plan)
            {
                api.Add(r);
                mine.Add(r);
            }
        }
        catch
        {
            Stop();
            throw;
        }
    }

    public string Stop()
    {
        string err = "";
        for (int i = mine.Count - 1; i >= 0; i--)
            try
            {
                api.Update(mine[i], true);
                mine.RemoveAt(i);
            }
            catch (Exception ex)
            {
                err += ex.Message + " ";
            }

        return err;
    }

    public void Verify()
    {
        foreach (var r in mine)
        {
            api.Update(r, false);
            if (r.bits == 32 && Native.Best(r.dest) != r.idx)
                throw new Exception("公司路由未生效 " + r.Key());
        }

        foreach (string s in new[]
        {
            "1.1.1.1",
            "208.67.222.222"
        }

        )
            if (!mine.Any(x => x.bits == 32 && x.dest == Row.IP(s)) && Native.Best(Row.IP(s)) != mine.Last().idx)
                throw new Exception("手机出口检查失败，请检查现有路由。");
    }

    public static string Host(string input)
    {
        string s = input.Trim();
        Uri u;
        if (!Uri.TryCreate(s.Contains("://") ? s : "http://" + s, UriKind.Absolute, out u) || !(u.Scheme == "http" || u.Scheme == "https") || u.UserInfo != "" || (u.HostNameType != UriHostNameType.IPv4 && u.HostNameType != UriHostNameType.Dns))
            throw new Exception("请输入 HTTP(S) 网址、域名或 IPv4 地址。");
        return u.IdnHost.ToLowerInvariant();
    }

    public static string[] Resolve(string[] sites)
    {
        var ips = new HashSet<string>();
        foreach (string h in sites)
        {
            var a = Dns.GetHostAddresses(h).Where(x => x.AddressFamily == AddressFamily.InterNetwork).ToArray();
            if (a.Length == 0)
                throw new Exception(h + " 没有 IPv4 解析结果。");
            foreach (var x in a)
            {
                byte b = x.GetAddressBytes()[0];
                if (b == 0 || b == 127 || b >= 224 || x.ToString().StartsWith("169.254."))
                    throw new Exception("不支持该地址 " + x);
                ips.Add(x.ToString());
            }
        }

        return ips.ToArray();
    }
}

class Window : Form
{
    ComboBox mode = new ComboBox(), corp = new ComboBox(), mobile = new ComboBox();
    TextBox input = new TextBox(), log = new TextBox();
    ListBox sites = new ListBox();
    Label status, info;
    Button start, stop;
    Panel panel = new Panel();
    Session session = new Session();
    string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DualRouteOSS", "settings.txt");
    string[] saved = new string[4];
    Link c, m;
    bool busy, loading = true;
    Timer timer = new Timer();
    Color teal = Color.FromArgb(0, 111, 107), ink = Color.FromArgb(23, 46, 68);
    T Put<T>(T x, int a, int b, int w, int h, string title, Control parent)
        where T : Control
    {
        x.SetBounds(a, b, w, h);
        x.Text = title;
        parent.Controls.Add(x);
        return x;
    }

    Label LabelAt(string t, int x, int y, int w, Control p)
    {
        return Put(new Label { TextAlign = ContentAlignment.MiddleLeft }, x, y, w, 29, t, p);
    }

    Button Btn(string t, int x, int y, int w, Control p, Action action)
    {
        var z = Put(new Button { FlatStyle = FlatStyle.Flat, BackColor = Color.White, Cursor = Cursors.Hand }, x, y, w, 36, t, p);
        z.FlatAppearance.BorderColor = Color.LightGray;
        z.Click += delegate
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log(e.Message);
            }
        };
        return z;
    }

    void Log(string text)
    {
        log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "   " + text + Environment.NewLine);
    }

    public Window()
    {
        Text = "双网分流助手  1.2   /   IPv4";
        ClientSize = new Size(700, 680);
        Font = new Font("Microsoft YaHei UI", 10);
        ForeColor = ink;
        BackColor = Color.FromArgb(242, 246, 249);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        LabelAt("双网分流助手", 24, 17, 300, this).Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
        status = LabelAt("●  已停止", 505, 18, 170, this);
        status.TextAlign = ContentAlignment.MiddleRight;
        Put(panel, 22, 62, 656, 410, "", this);
        panel.BackColor = Color.White;
        foreach (var box in new[]
        {
            mode,
            corp,
            mobile
        }

        )
        {
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.DropDownWidth = 560;
        }

        LabelAt("连接方案", 18, 16, 100, panel);
        Put(mode, 120, 17, 390, 30, "", panel);
        mode.Items.AddRange(new[] { "01    公司 Wi-Fi  +  手机 USB 共享", "02    公司有线  +  手机 Wi-Fi 热点" });
        Btn("刷新网卡", 524, 12, 112, panel, RefreshLinks);
        LabelAt("公司内网", 18, 62, 100, panel);
        Put(corp, 120, 63, 516, 30, "", panel);
        LabelAt("手机上网", 18, 104, 100, panel);
        Put(mobile, 120, 105, 516, 30, "", panel);
        info = LabelAt("", 18, 139, 620, panel);
        info.ForeColor = teal;
        LabelAt("公司网站   /   输入网址、域名或 IPv4，按回车添加", 18, 179, 600, panel);
        Put(input, 18, 216, 490, 30, "", panel);
        Btn("添加", 524, 211, 112, panel, AddSite);
        input.KeyDown += delegate (object o, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                try
                {
                    AddSite();
                }
                catch (Exception ex)
                {
                    Log(ex.Message);
                }
            }
        };
        Put(sites, 18, 258, 490, 100, "", panel);
        sites.IntegralHeight = false;
        sites.HorizontalScrollbar = true;
        Btn("删除选中", 524, 258, 112, panel, delegate
        {
            if (sites.SelectedIndex >= 0)
                sites.Items.RemoveAt(sites.SelectedIndex);
        });
        Btn("保存配置", 524, 320, 112, panel, SaveSettings);
        LabelAt("按 IP 分流，同一 IP 的全部端口都会走公司网。域名在启动时解析。", 18, 370, 625, panel);
        start = Btn("启动分流", 22, 487, 319, this, StartRun);
        start.BackColor = teal;
        start.ForeColor = Color.White;
        stop = Btn("停止并恢复", 355, 487, 323, this, EndRun);
        stop.Enabled = false;
        Put(log, 22, 537, 656, 93, "", this);
        log.Multiline = true;
        log.ReadOnly = true;
        log.BackColor = Color.White;
        log.ScrollBars = ScrollBars.Vertical;
        log.Height = 93;
        LabelAt("仅处理 IPv4。IPv6、代理和 VPN 可能改变出口。请在公司允许双网接入时使用。", 22, 638, 665, this).Font = new Font(Font.FontFamily, 9);
        int selected = 0;
        try
        {
            if (File.Exists(file))
            {
                var lines = File.ReadAllLines(file);
                selected = lines[0] == "1" ? 1 : 0;
                Array.Copy(lines, 1, saved, 0, 4);
                foreach (string h in lines.Skip(5))
                    sites.Items.Add(Session.Host(h));
            }
        }
        catch (Exception ex)
        {
            Log("读取配置失败 " + ex.Message);
        }

        mode.SelectedIndex = selected;
        mode.SelectedIndexChanged += delegate
        {
            RefreshLinks();
        };
        corp.SelectedIndexChanged += delegate
        {
            ShowLinks();
        };
        mobile.SelectedIndexChanged += delegate
        {
            ShowLinks();
        };
        timer.Interval = 15000;
        timer.Tick += delegate
        {
            try
            {
                CheckLinks();
                session.Verify();
            }
            catch (Exception ex)
            {
                Log(ex.Message);
                EndRun();
            }
        };
        FormClosing += delegate (object o, FormClosingEventArgs e)
        {
            if (busy)
            {
                e.Cancel = true;
                Log("正在解析，请稍候。");
            }
            else if (session.mine.Count > 0)
                EndRun();
        };
        Shown += delegate
        {
            RefreshLinks();
            Log("先连接两张网卡，核对名称和网关。停止或关闭窗口可撤销分流。");
        };
    }

    void AddSite()
    {
        string h = Session.Host(input.Text);
        if (!sites.Items.Contains(h))
            sites.Items.Add(h);
        sites.SelectedItem = h;
        input.Clear();
    }

    void ShowLinks()
    {
        if (loading)
            return;
        var a = corp.SelectedItem as Link;
        var b = mobile.SelectedItem as Link;
        info.Text = "公司网关   " + (a == null ? "未选择" : a.gw) + "          手机网关   " + (b == null ? "未选择" : b.gw);
        int k = mode.SelectedIndex * 2;
        if (a != null)
            saved[k] = a.id;
        if (b != null)
            saved[k + 1] = b.id;
    }

    void RefreshLinks()
    {
        loading = true;
        corp.Items.Clear();
        mobile.Items.Clear();
        try
        {
            var all = Link.Read();
            int k = mode.SelectedIndex * 2;
            foreach (var b in new[]
            {
                corp,
                mobile
            }

            )
            {
                bool wifi = (b == corp) == (k == 0);
                var q = all.Where(l => l.wifi == wifi).ToList();
                foreach (var l in q)
                    b.Items.Add(l);
                var known = q.FirstOrDefault(l => l.id == saved[k + (b == corp ? 0 : 1)]);
                var good = q.Where(l => !Regex.IsMatch(l.desc, "virtual|vmware|tap-|tunnel|vpn|hyper-v|atrust", RegexOptions.IgnoreCase)).ToList();
                var usb = good.Where(l => Regex.IsMatch(l.desc, "Remote NDIS|RNDIS|USB Tether|Apple Mobile Device", RegexOptions.IgnoreCase)).ToList();
                var pick = known ?? (good.Count == 1 ? good[0] : (k == 0 && b == mobile && usb.Count == 1 ? usb[0] : null));
                b.SelectedIndex = pick == null ? -1 : q.IndexOf(pick);
            }

            if (corp.Items.Count == 0 || mobile.Items.Count == 0)
                Log("缺少连接。请接通两路网络后点“刷新网卡”。");
        }
        finally
        {
            loading = false;
            ShowLinks();
        }
    }

    void SaveSettings()
    {
        if (input.Text.Trim() != "")
            AddSite();
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllLines(file, new[] { mode.SelectedIndex.ToString() }.Concat(saved).Concat(sites.Items.Cast<string>()));
        Log("配置已保存。");
    }

    void CheckLinks()
    {
        var links = Link.Read();
        if (!links.Any(c.Same) || !links.Any(m.Same))
            throw new Exception("连接或地址已改变，请刷新网卡。");
    }

    async void StartRun()
    {
        try
        {
            var beforeC = corp.SelectedItem as Link;
            var beforeM = mobile.SelectedItem as Link;
            RefreshLinks();
            c = corp.SelectedItem as Link;
            m = mobile.SelectedItem as Link;
            if (c == null || m == null)
            {
                var missing = c == null ? corp : mobile;
                throw new Exception((missing == corp ? "公司" : "手机") + (missing.Items.Count == 0 ? "网卡没有可用 IPv4 网关，请检查连接方案和共享状态。" : "有多张候选网卡，请在下拉框中选择。"));
            }

            if ((beforeC != null && !beforeC.Same(c)) || (beforeM != null && !beforeM.Same(m)))
                throw new Exception("网卡地址已更新，请核对后再点启动。");
            Log("公司 " + c.name + " → " + c.gw + "   |   手机 " + m.name + " → " + m.gw);
            if (sites.Items.Count == 0 && string.IsNullOrWhiteSpace(input.Text))
                throw new Exception("请先添加公司网站或 IPv4 地址。");
            SaveSettings();
            var hosts = sites.Items.Cast<string>().ToArray();
            busy = true;
            panel.Enabled = start.Enabled = false;
            status.Text = "●  正在检查";
            var task = Task.Run(() => Session.Resolve(hosts));
            if (await Task.WhenAny(task, Task.Delay(15000)) != task)
                throw new Exception("域名解析超时。");
            CheckLinks();
            var plan = Session.Plan(c, m, await task, Native.Active());
            session.Start(plan);
            session.Verify();
            timer.Start();
            status.Text = "●  分流运行中";
            status.ForeColor = teal;
            stop.Enabled = true;
            Log("公司 " + c.name + " ← " + string.Join(", ", task.Result) + "   |   普通 IPv4 → " + m.name);
        }
        catch (Exception ex)
        {
            Log("启动失败  " + ex.Message);
            EndRun();
        }
        finally
        {
            busy = false;
        }
    }

    void EndRun()
    {
        timer.Stop();
        string err = session.Stop();
        stop.Enabled = session.mine.Count > 0;
        panel.Enabled = start.Enabled = !stop.Enabled;
        status.ForeColor = ink;
        status.Text = stop.Enabled ? "●  请重试停止" : "●  已停止";
        Log(stop.Enabled ? "清理失败，请重试 " + err : "已停止。未更改原有默认路由。");
    }

    [STAThread]
    static void Main()
    {
        bool first;
        using (var gate = new System.Threading.Mutex(true, "Local\\DualRouteDesktop", out first))
        {
            if (!first)
            {
                MessageBox.Show("程序已打开。");
                return;
            }

            Application.EnableVisualStyles();
            Application.Run(new Window());
        }
    }
}
