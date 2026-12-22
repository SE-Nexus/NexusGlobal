using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Serialization;
using NetMQ;
using NetMQ.Sockets;
using NexusAPI.ConfigAPI;
using NexusAPI.Messages;
using NexusAPI.Networking;
using NexusAPI.Structures;
using NexusAPI.Utilities;
using NGController.Configs;
using NGController.Models;
using NGController.Services;
using NGController.SyncComponents;
using NGController.Utils;
using NGController.ViewModels;
using NGController.ViewModels.NexusSetup;
using NGController.Views.Pages;
using NGController.Views.Pages.NexusSetup;
using Msg = NexusAPI.Networking.Msg;

internal static class Program
{
    // Lobby 2 (own group 9), Scrapyard 3 + 4 (cluster 1, group 1), Galaxies 5 (cluster 2, group 2), Creative 6 (group 3)
    private const byte Lobby = 2, ScrapyardA = 3, ScrapyardB = 4, Galaxies = 5, Creative = 6;

    [STAThread]
    private static void Main(string[] args)
    {
        string output = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(output);
        NetUtils.setProtoClass(new LocalNetUtils());

        CheckConfigs();
        CheckGroupRules();
        CheckSaveFiles(Path.Combine(output, Guid.NewGuid().ToString()));

        BaseConfig config = CreateConfig();
        ControllerConfigService configService = CreateConfigService(config, Path.Combine(output, "TestConfig.cfg"));
        var groups = new SyncGroupService(configService);
        var online = new OnlineServerSync(configService, null!);
        SaveSync saves = CreateSaveSync(configService, online, groups, Path.Combine(output, Guid.NewGuid().ToString()));

        CheckControllerSaves(saves, online);
        CheckReplayQueue(saves, groups);
        CheckGroupChangeWhileRunning(config, configService);
        CheckNetworkFilter(config);
        CheckPages(configService, saves, groups, output);

        Console.WriteLine("All sync group checks passed. Live factions, balances and grid transfers still require staging servers.");
        // The network subscriber's background threads would otherwise keep the process open
        Environment.Exit(0);
    }

    private static void CheckConfigs()
    {
        var serializer = new XmlSerializer(typeof(BaseConfig));
        var old = (BaseConfig)serializer.Deserialize(new StringReader(
            "<BaseConfig><ConfiguredClusters><Cluster><ClusterID>1</ClusterID></Cluster></ConfiguredClusters>" +
            "<ConfiguredServers><Server><ServerID>3</ServerID><OnClusterID>1</OnClusterID></Server></ConfiguredServers></BaseConfig>"))!;
        Check(old.ConfiguredClusters.Count == 1 && old.ConfiguredServers.Count == 1, "Old configs still load");
        Check(old.ConfiguredClusters[0].SyncGroup == 0 && old.ConfiguredServers[0].SyncGroup == 0, "Old configs default to sync group 0");

        old.ConfiguredClusters[0].SyncGroup = 7;
        old.ConfiguredServers[0].SyncGroup = 8;
        var xml = new StringWriter();
        serializer.Serialize(xml, old);
        var reloaded = (BaseConfig)serializer.Deserialize(new StringReader(xml.ToString()))!;
        Check(reloaded.ConfiguredClusters[0].SyncGroup == 7 && reloaded.ConfiguredServers[0].SyncGroup == 8, "Sync groups are saved and reloaded");

        ClusterData cluster = NetUtils.Deserialize<ClusterData>(NetUtils.Serialize(reloaded.ConfiguredClusters[0].Serializable));
        ServerData server = NetUtils.Deserialize<ServerData>(NetUtils.Serialize(reloaded.ConfiguredServers[0].Serializable));
        Check(cluster.SyncGroup == 7 && server.SyncGroup == 8, "Sync groups are sent to servers");
    }

    private static void CheckGroupRules()
    {
        var clusters = new[] { new ClusterData { ClusterID = 1, SyncGroup = 4 } };
        Check(SyncGroups.GetGroup(new ServerData { OnClusterID = 1, SyncGroup = 9 }, clusters) == 4, "Sectored servers use their cluster's group");
        Check(SyncGroups.GetGroup(new ServerData { OnClusterID = 0, SyncGroup = 9 }, clusters) == 9, "Other servers use their own group");
        Check(SyncGroups.GetGroup(null, clusters) == 0, "Unknown servers are in group 0");

        ushort faction = (ushort)MessageType.FactionSync, heartbeat = (ushort)MessageType.HeartBeatRequest;
        Check(SyncGroups.ShouldProcess(faction, 3, 1, 1), "Player data passes inside a group");
        Check(!SyncGroups.ShouldProcess(faction, 3, 1, 2), "Player data is dropped between groups");
        Check(SyncGroups.ShouldProcess(faction, 1, 0, 2), "Controller messages always pass");
        Check(SyncGroups.ShouldProcess(heartbeat, 3, 1, 2), "Network wide messages pass between groups");
    }

    private static void CheckSaveFiles(string root)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "sandbox.sbc"), "existing");

        var zero = new SyncGroupSave(0, root);
        var one = new SyncGroupSave(1, root);
        Check(Text(zero.LatestSave) == "existing", "Group 0 loads the existing WorldSaves/sandbox.sbc");
        Check(one.LatestSave == null, "A new group starts empty");

        one.Save(Compressed("one"));
        Check(SpinWait.SpinUntil(() => HasText(one.FilePath, "one"), 5000), "A group writes its own save file");
        Check(HasText(zero.FilePath, "existing"), "Another group's save leaves group 0's file alone");
        Check(Text(new SyncGroupSave(1, root).LatestSave) == "one", "A group's save reloads after a restart");

        zero.Save(Compressed("zero"));
        zero.BackupIfNeeded(5);
        for (int i = 0; i < 3; i++)
            File.WriteAllText(Path.Combine(one.SaveFolder, $"sandbox_2000010100000{i}.bak"), "old");
        one.BackupIfNeeded(2);
        Check(Directory.GetFiles(one.SaveFolder, "*.bak").Length == 2, "The backup limit applies to each group");
        Check(Directory.GetFiles(root, "*.bak").Length == 1, "One group's backups do not delete another's");
    }

    private static void CheckControllerSaves(SaveSync saves, OnlineServerSync online)
    {
        PublishSave(saves, ScrapyardA, "scrapyard");
        PublishSave(saves, Galaxies, "galaxies");
        Check(RequestSave(saves, ScrapyardB) == "scrapyard", "Servers in the same cluster share a save");
        Check(RequestSave(saves, Galaxies) == "galaxies", "A second cluster keeps its own save");
        Check(RequestSave(saves, Creative) == null, "A group without a save is told it is new");
        Check(RequestSave(saves, Lobby) == null, "The shared lobby does not receive a cluster's save");

        online.onlineServers.Add(new OnlineServerModel(new OnlineServer()) { ServerId = Galaxies });
        Check(!saves.LoadOverride(2, Encoding.UTF8.GetBytes("import")), "Import is refused while the group has a server online");
        Check(saves.LoadOverride(3, Encoding.UTF8.GetBytes("import")), "Import works when only other groups are online");
        Check(RequestSave(saves, Creative) == "import" && RequestSave(saves, Galaxies) == "galaxies", "Import only changes the chosen group");
    }

    private static void CheckReplayQueue(SaveSync saves, SyncGroupService groups)
    {
        var commands = new CommandSync(groups);
        Enqueue(commands, ScrapyardA, MessageType.FactionSync);
        Enqueue(commands, Galaxies, MessageType.EconSync);
        Enqueue(commands, Galaxies, MessageType.IdentitySync);
        Check(Replay(commands, ScrapyardB).SequenceEqual(new[] { MessageType.FactionSync }), "A starting server only replays its own group's changes");

        PublishSave(saves, ScrapyardB, "scrapyard2");
        Check(Replay(commands, ScrapyardA).Length == 0, "A save clears its own group's queue");
        Check(Replay(commands, Galaxies).SequenceEqual(new[] { MessageType.EconSync, MessageType.IdentitySync }), "A save leaves other groups' queues alone");
    }

    private static void CheckGroupChangeWhileRunning(BaseConfig config, ControllerConfigService configService)
    {
        var groups = new SyncGroupService(configService);
        groups.SetActiveGroup(ScrapyardA);
        config.ConfiguredClusters[0].SyncGroup = 2;
        Check(groups.GetGroup(ScrapyardA) == 1, "A running server keeps its group when the config changes");
        groups.SetActiveGroup(ScrapyardA);
        Check(groups.GetGroup(ScrapyardA) == 2, "A restarted server uses its new group");
        config.ConfiguredClusters[0].SyncGroup = 1;
    }

    // Sends real network messages to a subscriber set up like the plugin on server 4
    private static void CheckNetworkFilter(BaseConfig config)
    {
        byte GroupOf(byte id) => SyncGroups.GetGroup(config.ConfiguredServers.FirstOrDefault(x => x.ServerID == id)?.Serializable,
            config.ConfiguredClusters.Select(x => x.Serializable));

        using var publisher = new PublisherSocket();
        int port = publisher.BindRandomPort("tcp://127.0.0.1");
        using var subscriber = new NetSubscriber("127.0.0.1", (ushort)port, ScrapyardB);
        var received = new List<(byte From, MessageType Type)>();
        void Receive(Msg msg) { lock (received) received.Add((msg.fromServer, msg.getPubSubType())); }
        int Count() { lock (received) return received.Count; }

        NetSubscriber.TrySubscribe(MessageType.FactionSync, Receive);
        NetSubscriber.TrySubscribe(MessageType.HeartBeatRequest, Receive);

        void Send(byte from, MessageType type)
        {
            Msg msg = Msg.CreateMessage(new ServerSaveStructure(), (ushort)type);
            publisher.SendMultipartMessage(new NetMQMessage(new[]
            {
                new[] { (byte)0, (byte)type, (byte)0 }, new[] { from }, NetUtils.Serialize(msg)
            }));
        }

        // The controller's messages always pass, so use them to wait for the subscription and as an end marker
        Check(SpinWait.SpinUntil(() => { Send(1, MessageType.FactionSync); Thread.Sleep(50); return Count() > 0; }, 10000), "The subscriber connects");

        (byte, MessageType)[] SendAll()
        {
            lock (received) received.Clear();
            Send(ScrapyardA, MessageType.FactionSync);
            Send(Galaxies, MessageType.FactionSync);
            Send(Galaxies, MessageType.HeartBeatRequest);
            Send(1, MessageType.HeartBeatRequest);
            SpinWait.SpinUntil(() => { lock (received) return received.Contains((1, MessageType.HeartBeatRequest)); }, 5000);
            lock (received) return received.Where(x => x.From != 1).ToArray();
        }

        NetSubscriber.MessageFilter = null;
        SpinWait.SpinUntil(() => false, 200);
        Check(SendAll().Length == 3, "Without a filter every message is processed, as on the controller");

        NetSubscriber.MessageFilter = msg => SyncGroups.ShouldProcess(msg.PublishChannel, msg.fromServer, GroupOf(msg.fromServer), GroupOf(ScrapyardB));
        Check(SendAll().SequenceEqual(new[] { (ScrapyardA, MessageType.FactionSync), (Galaxies, MessageType.HeartBeatRequest) }),
            "With the filter only the other cluster's player data is dropped");
        NetSubscriber.MessageFilter = null;
    }

    private static void CheckPages(ControllerConfigService configService, SaveSync saves, SyncGroupService groups, string output)
    {
        var app = new Application();
        app.Resources = (ResourceDictionary)XamlReader.Parse("""
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml">
                <ResourceDictionary.MergedDictionaries>
                    <ui:ThemesDictionary Theme="Dark" />
                    <ui:ControlsDictionary />
                </ResourceDictionary.MergedDictionaries>
            </ResourceDictionary>
            """);

        var sql = (ControllerSQLService)RuntimeHelpers.GetUninitializedObject(typeof(ControllerSQLService));
        var data = new ControllerDataViewModel(sql, configService, saves, groups);
        var dataPage = new ControllerDataPage(data, saves, null!);
        Render(dataPage, app, Path.Combine(output, "Sync-Data.png"));
        var groupBox = (ComboBox)dataPage.FindName("SyncGroupComboBox");
        Check(groupBox.Items.Cast<byte>().SequenceEqual(new byte[] { 0, 1, 2, 3, 9 }), "The data page lists every sync group");
        groupBox.SelectedItem = (byte)2;
        Check(data.SelectedSyncGroup == 2 && data.SandboxSize == saves.GetSandboxSize(2), "Choosing a group shows its save size");

        Render(new ClusterSetupPage(new ClusterSetupViewModel(configService)), app, Path.Combine(output, "Clusters.png"));

        var scripts = (ScriptService)RuntimeHelpers.GetUninitializedObject(typeof(ScriptService));
        var servers = new ServerSetupViewModel(configService, scripts);
        var serverPage = new ServerSetupPage(servers, null!);
        ((DataGrid)serverPage.FindName("ServerDataGrid")).SelectedItem = configService.MainConfigs.ConfiguredServers.First(x => x.ServerID == Creative);
        Render(serverPage, app, Path.Combine(output, "Servers.png"));
        var groupText = (TextBox)serverPage.FindName("SyncGroupTextBox");
        Check(groupText.Text == "3" && groupText.Visibility == Visibility.Visible, "The server page shows a standalone server's group");
        servers.SelectedServer = configService.MainConfigs.ConfiguredServers.First(x => x.ServerID == Galaxies);
        Check(groupText.Visibility != Visibility.Visible, "The server page hides the group for sectored servers");
    }

    private static BaseConfig CreateConfig()
    {
        var config = new BaseConfig();
        // Used by Server and Cluster, which cannot take constructor parameters
        typeof(ControllerConfigService).GetProperty("Current", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, config);
        config.ConfiguredClusters.Add(new Cluster { ClusterID = 1, ClusterName = "Scrapyard", LobbyServerID = Lobby, SyncGroup = 1 });
        config.ConfiguredClusters.Add(new Cluster { ClusterID = 2, ClusterName = "Galaxies", LobbyServerID = Lobby, SyncGroup = 2 });
        config.ConfiguredServers.Add(new Server { ServerID = Lobby, Name = "Lobby", SectorType = ServerType.SyncedNonSectored, SyncGroup = 9 });
        config.ConfiguredServers.Add(new Server { ServerID = ScrapyardA, Name = "Scrapyard A", OnClusterID = 1 });
        config.ConfiguredServers.Add(new Server { ServerID = ScrapyardB, Name = "Scrapyard B", OnClusterID = 1 });
        config.ConfiguredServers.Add(new Server { ServerID = Galaxies, Name = "Galaxies", OnClusterID = 2 });
        config.ConfiguredServers.Add(new Server { ServerID = Creative, Name = "Creative", SectorType = ServerType.SyncedNonSectored, SyncGroup = 3 });
        return config;
    }

    // A config service holding the given config, without the real constructor (which creates folders and loads files
    // next to the application).
    private static ControllerConfigService CreateConfigService(BaseConfig config, string path)
    {
        var service = (ControllerConfigService)RuntimeHelpers.GetUninitializedObject(typeof(ControllerConfigService));
        typeof(ControllerConfigService).GetField("_LocalAppConfigs", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(service, new SharedPersistent<BaseConfig>(path, config));
        return service;
    }

    // A save service that uses the given folder, without the real constructor (which uses the controller's own
    // WorldSaves folder and starts the backup timer).
    private static SaveSync CreateSaveSync(ControllerConfigService configs, OnlineServerSync online, SyncGroupService groups, string folder)
    {
        Directory.CreateDirectory(folder);
        var saves = (SaveSync)RuntimeHelpers.GetUninitializedObject(typeof(SaveSync));
        void Set(string field, object value) => typeof(SaveSync).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(saves, value);
        Set("configs", configs);
        Set("onlineServers", online);
        Set("syncGroups", groups);
        Set("groupSaves", new Dictionary<byte, SyncGroupSave>());
        typeof(SaveSync).GetProperty(nameof(SaveSync.SaveFolder))!.SetValue(saves, folder);
        return saves;
    }

    private static void PublishSave(SaveSync saves, byte server, string text)
    {
        Msg msg = Msg.CreateMessage(new ServerSaveStructure { SaveData = Compressed(text) }, (ushort)MessageType.SavePublished);
        msg.fromServer = server;
        Invoke(saves, "ProcessSaveReceived", msg);
    }

    private static string? RequestSave(SaveSync saves, byte server)
    {
        Msg msg = Msg.CreateMessage(new ServerSaveStructure { RequestingSave = true }, 0);
        msg.fromServer = server;
        Check(((Task<bool>)Invoke(saves, "GetSaveResponse", msg)!).GetAwaiter().GetResult(), $"Server {server} gets a save reply");
        msg.GetMessage(out ServerSaveStructure reply);
        return reply.EmptySave ? null : Text(reply.SaveData);
    }

    private static void Enqueue(CommandSync commands, byte server, MessageType type)
    {
        Invoke(commands, "ReceivedMsg", new Msg { fromServer = server, PublishChannel = (ushort)type });
    }

    private static MessageType[] Replay(CommandSync commands, byte server)
    {
        Msg msg = Msg.CreateMessage(new CommandQueueRequest(), 0);
        msg.fromServer = server;
        Check(((Task<bool>)Invoke(commands, "Received", msg)!).GetAwaiter().GetResult(), $"Server {server} gets a queue reply");
        msg.GetMessage(out CommandQueueRequest reply);
        return reply.msgQueue.Select(x => x.getPubSubType()).ToArray();
    }

    private static object? Invoke(object target, string method, Msg msg)
    {
        return target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, new object[] { msg });
    }

    private static byte[] Compressed(string text) => Encoding.UTF8.GetBytes(text).Compress();

    private static string Text(byte[] compressed) => Encoding.UTF8.GetString(compressed.Decompress());

    private static bool HasText(string path, string expected)
    {
        try { return File.Exists(path) && File.ReadAllText(path) == expected; }
        catch (IOException) { return false; }
    }

    private static void Render(Page page, Application app, string path)
    {
        page.Background = (Brush)app.Resources["ApplicationBackgroundBrush"];
        page.Width = 1100;
        page.Height = 700;
        page.Measure(new Size(1100, 700));
        page.Arrange(new Rect(0, 0, 1100, 700));
        // Allow the data grids to size their columns before rendering
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        page.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1100, 700, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(page);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
    }
}
