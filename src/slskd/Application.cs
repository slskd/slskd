// <copyright file="Application.cs" company="JP Dillingham">
//           ▄▄▄▄     ▄▄▄▄     ▄▄▄▄
//     ▄▄▄▄▄▄█  █▄▄▄▄▄█  █▄▄▄▄▄█  █
//     █__ --█  █__ --█    ◄█  -  █
//     █▄▄▄▄▄█▄▄█▄▄▄▄▄█▄▄█▄▄█▄▄▄▄▄█
//   ┍━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━ ━━━━ ━  ━┉   ┉     ┉
//   │ Copyright (c) JP Dillingham.
//   │
//   │ This program is free software: you can redistribute it and/or modify
//   │ it under the terms of the GNU Affero General Public License as published
//   │ by the Free Software Foundation, version 3.
//   │
//   │ This program is distributed in the hope that it will be useful,
//   │ but WITHOUT ANY WARRANTY; without even the implied warranty of
//   │ MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//   │ GNU Affero General Public License for more details.
//   │
//   │ You should have received a copy of the GNU Affero General Public License
//   │ along with this program.  If not, see https://www.gnu.org/licenses/.
//   │
//   │ This program is distributed with Additional Terms pursuant to Section 7
//   │ of the AGPLv3.  See the LICENSE file in the root directory of this
//   │ project for the complete terms and conditions.
//   │
//   │ https://slskd.org
//   │
//   ├╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌ ╌ ╌╌╌╌ ╌
//   │ SPDX-FileCopyrightText: JP Dillingham
//   │ SPDX-License-Identifier: AGPL-3.0-only
//   ╰───────────────────────────────────────────╶──── ─ ─── ─  ── ──┈  ┈
// </copyright>

using Microsoft.Extensions.Options;

namespace slskd
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Reflection;
    using System.Runtime;
    using System.Runtime.InteropServices;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.AspNetCore.SignalR;
    using Microsoft.Extensions.Caching.Memory;
    using Microsoft.Extensions.Hosting;
    using Serilog;
    using Serilog.Events;
    using slskd.Configuration;
    using slskd.Core.API;
    using slskd.Events;
    using slskd.Files;
    using slskd.Integrations.Pushbullet;
    using slskd.Messaging;
    using slskd.Relay;
    using slskd.Search;
    using slskd.Shares;
    using slskd.Telemetry;
    using slskd.Transfers;
    using slskd.Users;
    using Soulseek;
    using Soulseek.Diagnostics;

    public interface IApplication : IHostedService
    {
        public Task CheckVersionAsync();
        public void CollectGarbage();
    }

    public sealed class Application : IApplication
    {
        /// <summary>
        ///     The name of the default user group.
        /// </summary>
        public const string DefaultGroup = "default";

        /// <summary>
        ///     The name of the privileged user group.
        /// </summary>
        public const string PrivilegedGroup = "privileged";

        /// <summary>
        ///     The name of the leecher user group.
        /// </summary>
        public const string LeecherGroup = "leechers";

        /// <summary>
        ///     The name of the blacklisted user group.
        /// </summary>
        [Obsolete("use IsBlacklisted instead")]
        public const string BlacklistedGroup = "blacklisted";

        private static readonly string ApplicationShutdownTransferExceptionMessage = "Application shut down";

#pragma warning disable SA1306 // Field names should begin with lower-case letter
        private static int EnqueueQueueDepth = 0;
        private static double CurrentEnqueueLatency = 0;
        private static int IncomingSearchRequestQueueDepth = 0;
#pragma warning restore SA1306 // Field names should begin with lower-case letter

        public Application(
            OptionsAtStartup optionsAtStartup,
            IOptionsMonitor<Options> optionsMonitor,
            IManagedState<State> state,
            ISoulseekClient soulseekClient,
            FileService fileService,
            ConnectionWatchdog connectionWatchdog,
            TransferService transferService,
            IBrowseTracker browseTracker,
            IRoomService roomService,
            IUserService userService,
            IMessagingService messagingService,
            IShareService shareService,
            ISearchService searchService,
            IPushbulletService pushbulletService,
            IRelayService relayService,
            IHubContext<ApplicationHub> applicationHub,
            IHubContext<LogsHub> logHub,
            EventBus eventBus)
        {
            Console.CancelKeyPress += (_, args) =>
            {
                ShuttingDown = true;
                Program.MasterCancellationTokenSource.Cancel(swallowObjectDisposedException: true);
                Log.Warning("Received SIGINT");
            };

            foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGTERM })
            {
                PosixSignals.Add(PosixSignalRegistration.Create(signal, context =>
                {
                    ShuttingDown = true;
                    Program.MasterCancellationTokenSource.Cancel(swallowObjectDisposedException: true);
                    Log.Fatal("Received {Signal}", signal);
                    Environment.Exit(1);
                }));
            }

            OptionsAtStartup = optionsAtStartup;

            OptionsMonitor = optionsMonitor;
            OptionsMonitor.OnChange(async options => await OptionsMonitor_OnChange(options));

            EventBus = eventBus;

            IncomingSearchRequestSemaphore = new SemaphoreSlim(
                initialCount: OptionsAtStartup.Throttling.Search.Incoming.Concurrency,
                maxCount: OptionsAtStartup.Throttling.Search.Incoming.Concurrency);

            PreviousOptions = OptionsMonitor.CurrentValue;

            Flags = Program.Flags;

            var regexOptions = RegexOptions.Compiled;

            if (!Flags.CaseSensitiveRegEx)
            {
                regexOptions |= RegexOptions.IgnoreCase;
            }

            CompiledSearchRequestFilters = OptionsAtStartup.Filters.Search.Request
                .Select(f => new Regex(f, regexOptions))
                .ToList()
                .AsReadOnly();

            State = state;
            State.OnChange(state => State_OnChange(state));

            Files = fileService;

            Shares = shareService;
            Shares.StateMonitor.OnChange(state => ShareState_OnChange(state));

            Search = searchService;

            Transfers = transferService;
            BrowseTracker = browseTracker;
            Pushbullet = pushbulletService;

            RoomService = roomService;
            Users = userService;
            Messaging = messagingService;
            ApplicationHub = applicationHub;

            Relay = relayService;
            Relay.StateMonitor.OnChange(relayState => State.SetValue(state => state with { Relay = relayState.Current }));

            LogHub = logHub;
            Program.LogEmitted += (_, log) => LogHub.EmitLogAsync(log);

            Client = soulseekClient;

            Client.DiagnosticGenerated += Client_DiagnosticGenerated;

            Client.TransferStateChanged += Client_TransferStateChanged;
            Client.TransferProgressUpdated += Client_TransferProgressUpdated;

            Client.BrowseProgressUpdated += Client_BrowseProgressUpdated;
            Client.UserStatusChanged += Client_UserStatusChanged;
            Client.PrivateMessageReceived += Client_PrivateMessageReceived;

            Client.PrivateRoomMembershipAdded += (e, room) => Log.Information("Added to private room {Room}", room);
            Client.PrivateRoomMembershipRemoved += (e, room) => Log.Information("Removed from private room {Room}", room);
            Client.PrivateRoomModerationAdded += (e, room) => Log.Information("Promoted to moderator in private room {Room}", room);
            Client.PrivateRoomModerationRemoved += (e, room) => Log.Information("Demoted from moderator in private room {Room}", room);

            Client.RoomMessageReceived += Client_RoomMessageReceived;
            Client.Disconnected += Client_Disconnected;
            Client.Connected += Client_Connected;
            Client.LoggedIn += Client_LoggedIn;
            Client.StateChanged += Client_StateChanged;
            Client.DistributedNetworkStateChanged += Client_DistributedNetworkStateChanged;
            Client.DownloadDenied += (e, args) => Log.Error("Download of {Filename} from {Username} was denied by the remote user: {Message}", args.Filename, args.Username, args.Message);
            Client.DownloadFailed += (e, args) => Log.Error("Download of {Filename} from {Username} reported as failed by the remote user", args.Filename, args.Username);

            Client.ExcludedSearchPhrasesReceived += Client_ExcludedSearchPhrasesReceived;

            ConnectionWatchdog = connectionWatchdog;

            Clock.EveryMinute += Clock_EveryMinute;
            Clock.EveryThirtySeconds += Clock_EveryThirtySeconds;
            Clock.EveryFiveMinutes += Clock_EveryFiveMinutes;
            Clock.EveryThirtyMinutes += Clock_EveryThirtyMinutes;
            Clock.EveryHour += Clock_EveryHour;
        }

        /// <summary>
        ///     Gets a value indicating whether the application is in the process of shutting down.
        /// </summary>
        public static bool IsShuttingDown => Environment.HasShutdownStarted || ShuttingDown;

        private static bool ShuttingDown { get; set; } = false;
        private static List<PosixSignalRegistration> PosixSignals { get; } = [];

        private ISoulseekClient Client { get; set; }
        private FileService Files { get; }
        private IRoomService RoomService { get; set; }
        private IBrowseTracker BrowseTracker { get; set; }
        private ConnectionWatchdog ConnectionWatchdog { get; }
        private IMessagingService Messaging { get; set; }
        private ILogger Log { get; set; } = Serilog.Log.ForContext<Application>();
        private ConcurrentDictionary<string, ILogger> Loggers { get; } = new ConcurrentDictionary<string, ILogger>();
        private Options Options => OptionsMonitor.CurrentValue;
        private OptionsAtStartup OptionsAtStartup { get; set; }
        private IOptionsMonitor<Options> OptionsMonitor { get; set; }
        private SemaphoreSlim OptionsSyncRoot { get; } = new SemaphoreSlim(1, 1);
        private SemaphoreSlim GlobalEnqueueSemaphore { get; } = new SemaphoreSlim(10, 10);
        private SemaphoreSlim UserEnqueueSemaphoreSyncRoot { get; } = new SemaphoreSlim(1, 1);
        private ConcurrentDictionary<string, SemaphoreSlim> UserEnqueueSemaphores { get; } = new ConcurrentDictionary<string, SemaphoreSlim>();
        private Options PreviousOptions { get; set; }
        private IPushbulletService Pushbullet { get; }
        private DateTime SharesRefreshStarted { get; set; }
        private IManagedState<State> State { get; }
        private TransferService Transfers { get; init; }
        private IHubContext<ApplicationHub> ApplicationHub { get; set; }
        private IHubContext<LogsHub> LogHub { get; set; }
        private EventBus EventBus { get; }
        private IUserService Users { get; set; }
        private IShareService Shares { get; set; }
        private ISearchService Search { get; set; }
        private IRelayService Relay { get; set; }
        private IMemoryCache Cache { get; set; } = new MemoryCache(new MemoryCacheOptions());
        private IReadOnlyList<Regex> CompiledSearchRequestFilters { get; set; } = [];
        private IReadOnlyList<Guid> ActiveDownloadIdsAtPreviousShutdown { get; set; } = [];
        private Options.FlagsOptions Flags { get; set; }
        private IReadOnlyList<string> ExcludedSearchPhrases { get; set; } = [];
        private SemaphoreSlim IncomingSearchRequestSemaphore { get; set; }

        public void CollectGarbage()
        {
            var sw = new Stopwatch();

            Log.Debug("Collecting garbage");

            sw.Start();

            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
#pragma warning disable S1215 // "GC.Collect" should not be called
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
#pragma warning restore S1215 // "GC.Collect" should not be called

            sw.Stop();

            Log.Debug("Garbage collection completed in {Duration}ms", sw.ElapsedMilliseconds);
        }

        /// <summary>
        ///     Gets the version of the latest application release.
        /// </summary>
        /// <returns>The operation context.</returns>
        public async Task CheckVersionAsync()
        {
            if (Program.IsDevelopment)
            {
                Log.Information("Skipping version check for Development build");
                return;
            }

            if (Program.IsCanary)
            {
                // todo: use the docker hub API to find the latest canary tag
                Log.Information("Skipping version check for Canary build; check for updates manually.");
                return;
            }

            Log.Information("Checking GitHub Releases for latest version");

            try
            {
                var latestVersion = await GitHub.GetLatestReleaseVersion(
                    organization: Program.AppName,
                    repository: Program.AppName,
                    userAgent: $"{Program.AppName} v{Program.FullVersion}");

                if (latestVersion > Version.Parse(Program.SemanticVersion))
                {
                    State.SetValue(state => state with { Version = state.Version with { Latest = latestVersion.ToString(), IsUpdateAvailable = true } });
                    Log.Information("A new version is available! {CurrentVersion} -> {LatestVersion}", Program.SemanticVersion, latestVersion);
                }
                else
                {
                    State.SetValue(state => state with { Version = state.Version with { Latest = Program.SemanticVersion, IsUpdateAvailable = false } });
                    Log.Information("Version {CurrentVersion} is up to date.", Program.SemanticVersion);
                }
            }
            catch (Exception ex)
            {
                Log.Warning("Failed to check version: {Message}", ex.Message);
                throw;
            }
        }

        async Task IHostedService.StartAsync(CancellationToken cancellationToken)
        {
            Log.Information("Application started");

            Log.Debug("Cleaning up any dangling records");

            // if the application shut down "uncleanly", transfers may need to be cleaned up. we deliberately don't allow these
            // records to be updated if the application has started to shut down so that we can do this cleanup and properly
            // disposition them as having failed due to an application shutdown, instead of some random exception thrown while
            // things are being disposed.
            var activeUploads = Transfers.Uploads.List(t => t.EndedAt == null || !TransferStateCategories.Completed.Contains(t.State), includeRemoved: true);

            foreach (var upload in activeUploads)
            {
                Log.Debug("Cleaning up dangling upload {Filename} to {Username}", upload.Filename, upload.Username);
                upload.State = TransferStates.Completed | TransferStates.Errored;
                upload.EndedAt = DateTime.UtcNow;
                upload.Exception = ApplicationShutdownTransferExceptionMessage;
                Transfers.Uploads.Update(upload);
            }

            var activeDownloads = Transfers.Downloads.List(t => t.EndedAt == null || !TransferStateCategories.Completed.Contains(t.State), includeRemoved: true);

            foreach (var download in activeDownloads)
            {
                Log.Debug("Cleaning up dangling download {Filename} from {Username}", download.Filename, download.Username);
                download.State = TransferStates.Completed | TransferStates.Errored;
                download.EndedAt = DateTime.UtcNow;
                download.Exception = ApplicationShutdownTransferExceptionMessage;
                Transfers.Downloads.Update(download);
            }

            /*
                search records can be left 'dangling' as well. responses are held in memory and saved to the database
                when the search is complete, so when a search 'dangles' all responses have been lost. to avoid discrepancies,
                we need to zero the response and file counts as well as set the state and EndedAt.
            */
            var activeSearches = await Search.ListAsync(s => s.EndedAt == null || !s.State.HasFlag(SearchStates.Completed));

            foreach (var search in activeSearches)
            {
                Log.Debug("Cleaning up dangling search {Query} started {StartedAt}", search.SearchText, search.StartedAt);
                search.Responses = [];
                search.ResponseCount = 0;
                search.FileCount = 0;
                search.LockedFileCount = 0;
                search.State = SearchStates.Completed | SearchStates.TimedOut;
                search.EndedAt = DateTime.UtcNow;

                Search.Update(search);
            }

            // save the ids of any downloads that were active, so we can re-enqueue them after we've connected and logged in.
            // we need to check the database before we re-request to make sure the user didn't remove them from the UI while
            // the application was running, but before it was logged in. so just save the ids.
            ActiveDownloadIdsAtPreviousShutdown = activeDownloads.Select(d => d.Id).ToList().AsReadOnly();
            Log.Debug("Downloads to resume upon connection: {Ids}", ActiveDownloadIdsAtPreviousShutdown.ToJson());

            Log.Debug("Configuring client");

            ProxyOptions proxyOptions = default;

            if (OptionsAtStartup.Soulseek.Connection.Proxy.Enabled)
            {
                proxyOptions = new ProxyOptions(
                    address: OptionsAtStartup.Soulseek.Connection.Proxy.Address,
                    port: OptionsAtStartup.Soulseek.Connection.Proxy.Port.Value,
                    username: OptionsAtStartup.Soulseek.Connection.Proxy.Username,
                    password: OptionsAtStartup.Soulseek.Connection.Proxy.Password);
            }

            var connectionOptions = new ConnectionOptions(
                readBufferSize: OptionsAtStartup.Soulseek.Connection.Buffer.Read,
                writeBufferSize: OptionsAtStartup.Soulseek.Connection.Buffer.Write,
                writeQueueSize: int.MaxValue, // no write queue for peer, server or transfer connections
                connectTimeout: OptionsAtStartup.Soulseek.Connection.Timeout.Connect,
                inactivityTimeout: OptionsAtStartup.Soulseek.Connection.Timeout.Inactivity,
                proxyOptions: proxyOptions);

            // os-specific keepalive is configured for long-lived connections for the server and distributed parent/children
            var serverOptions = connectionOptions.With(
                inactivityTimeout: -1, // don't disconnect due to inactivity
                configureSocket: socket =>
                {
                    ConfigureSocketKeepaliveOptions(socket, OptionsAtStartup.Soulseek.Connection);

                    if (OptionsAtStartup.Soulseek.Connection.Mtu.HasValue)
                    {
                        ConfigureSocketMtu(socket, OptionsAtStartup.Soulseek.Connection.Mtu.Value);
                    }
                });

            var distributedOptions = connectionOptions.With(
                writeQueueSize: OptionsAtStartup.Soulseek.Connection.Buffer.WriteQueue, // write queue set to keep distributed children from impacting performance
                configureSocket: socket => ConfigureSocketKeepaliveOptions(socket, OptionsAtStartup.Soulseek.Connection));

            var transferOptions = connectionOptions.With(
                readBufferSize: OptionsAtStartup.Soulseek.Connection.Buffer.Transfer,
                writeBufferSize: OptionsAtStartup.Soulseek.Connection.Buffer.Transfer,
                inactivityTimeout: OptionsAtStartup.Soulseek.Connection.Timeout.Transfer);

            var patch = new SoulseekClientOptionsPatch(
                listenIPAddress: IPAddress.Parse(OptionsAtStartup.Soulseek.ListenIpAddress),
                listenPort: OptionsAtStartup.Soulseek.ListenPort,
                enableListener: true,
                userEndPointCache: new UserEndPointCache(),
                distributedChildLimit: OptionsAtStartup.Soulseek.DistributedNetwork.ChildLimit,
                enableDistributedNetwork: !OptionsAtStartup.Soulseek.DistributedNetwork.Disabled,
                acceptDistributedChildren: !OptionsAtStartup.Soulseek.DistributedNetwork.DisableChildren,
                maximumUploadSpeed: OptionsAtStartup.Transfers.Upload.SpeedLimit,
                maximumDownloadSpeed: OptionsAtStartup.Transfers.Download.SpeedLimit,
                autoAcknowledgePrivateMessages: false,
                acceptPrivateRoomInvitations: true,
                serverConnectionOptions: serverOptions,
                peerConnectionOptions: connectionOptions,
                transferConnectionOptions: transferOptions,
                distributedConnectionOptions: distributedOptions,
                userInfoResolver: UserInfoResolver,
                browseResponseResolver: BrowseResponseResolver,
                directoryContentsResolver: DirectoryContentsResponseResolver,
                enqueueDownload: EnqueueDownload,
                searchResponseCache: new SearchResponseCache(),
                searchResponseResolver: SearchResponseResolver,
                placeInQueueResolver: PlaceInQueueResolver);

            await Client.ReconfigureOptionsAsync(patch);

            Log.Debug("Client configured");
            Log.Information("Listening for incoming connections on {IP}:{Port}", OptionsAtStartup.Soulseek.ListenIpAddress, OptionsAtStartup.Soulseek.ListenPort);

            if (OptionsAtStartup.Soulseek.Connection.Proxy.Enabled)
            {
                Log.Information($"Using Proxy {OptionsAtStartup.Soulseek.Connection.Proxy.Address}:{OptionsAtStartup.Soulseek.Connection.Proxy.Port}");
            }

            if (!OptionsAtStartup.Flags.NoVersionCheck)
            {
                _ = CheckVersionAsync();
            }

            if (!OptionsAtStartup.Flags.NoShareScan)
            {
                try
                {
                    await Shares.InitializeAsync(forceRescan: OptionsAtStartup.Flags.ForceShareScan);
                }
                catch (Exception)
                {
                    Log.Error("Failed to initialize shares. Sharing is disabled");
                }
            }

            // the placement of this may be a bit contentious long term; when the clock starts, all of the
            // scheduled tasks will fire for the first time. the clock EventArgs contain a FirstRun flag
            // to help timed logic decide whether to run, but as a safeguard the start is delayed until
            // *just* before the application connects to the server/controller, meaning all configuration
            // and bootup tasks are complete. if this needs to be moved higher, a way to defer tasks from
            // the first run of the clock will need to be introduced, and those deferred tasks will need
            // to be executed around here somewhere.
            Log.Information("Starting system clock...");
            await Clock.StartAsync();
            Log.Information("System clock started");

            if (OptionsAtStartup.Relay.Enabled && OptionsAtStartup.Relay.Mode.ToEnum<RelayMode>() == RelayMode.Agent)
            {
                Log.Information("Running in Agent relay mode; not connecting to the Soulseek server.");
                await Relay.Client.StartAsync(cancellationToken);
            }
            else
            {
                if (OptionsAtStartup.Relay.Enabled)
                {
                    Log.Information("Running in Controller relay mode.  Listening for incoming Agent connections.");

                    if (OptionsAtStartup.Relay.Mode.ToEnum<RelayMode>() == RelayMode.Debug)
                    {
                        Log.Warning("Running in Debug relay mode; connecting to controller");
                        _ = Relay.Client.StartAsync(cancellationToken);
                    }
                }

                if (OptionsAtStartup.Flags.NoConnect)
                {
                    Log.Warning("Not connecting to the Soulseek server; 'no-connect' option is enabled");
                }
                else if (string.IsNullOrEmpty(OptionsAtStartup.Soulseek.Username) || string.IsNullOrEmpty(OptionsAtStartup.Soulseek.Password))
                {
                    Log.Warning($"Not connecting to the Soulseek server; username and/or password invalid.  Specify valid credentials and manually connect, or update config and restart.");
                }
                else
                {
                    ConnectionWatchdog.Start();
                }
            }
        }

        Task IHostedService.StopAsync(CancellationToken cancellationToken)
        {
            ShuttingDown = true;
            Log.Warning("Application is shutting down");

            Clock.Stop();

            Client.Disconnect("Shutting down", new ApplicationShutdownException("Shutting down"));
            Client.Dispose();
            Log.Information("Client stopped");
            return Task.CompletedTask;
        }

        private void ConfigureSocketKeepaliveOptions(Socket socket, Options.SoulseekOptions.ConnectionOptions options)
        {
            /*
                os-specific keepalive is configured for long-lived connections for the server and distributed parent/children
                there may be legitimate reasons for these connections to go idle, and for that reason we can't use an inactivity watchdog
                to determine when they are dead.

                the intent, assuming the inactivity option is set to 15 seconds, is to send a keepalive probe after 15 seconds of inactivity,
                and then again every 15 seconds until a total of 3 unanswered probes are sent, after which the socket will disconnect.
            */
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

                if (System.OperatingSystem.IsWindows() && OptionsAtStartup.Flags.LegacyWindowsTcpKeepalive)
                {
                    return;
                }

                // the following will throw an exception on operating systems prior to Windows 10, version 1709 (and whatever Server SKU that corresponds to)
                // see: https://learn.microsoft.com/en-us/windows/win32/winsock/ipproto-tcp-socket-options
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3); // TCP_KEEPCNT
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, options.Timeout.Inactivity / 1000); // TCP_KEEPIDLE
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, options.Timeout.Inactivity / 1000); // TCP_KEEPINTVL
            }
            catch (SocketException ex)
            {
                Log.Warning("Failed to configure connection keepalive settings: \"{Message}\". Performance is degraded. Set the configuration flag \"Legacy Windows TCP Keepalive\" to avoid this.", ex.Message);
            }
        }

        private void ConfigureSocketMtu(Socket socket, int mtu)
        {
            /*
                limits the size of the packets sent and received on this connection to the given MTU. there's no per-socket MTU setting,
                so this is done by setting TCP_MAXSEG to the MTU minus the IPv4 and TCP headers (20 bytes each)

                Windows is skipped because it only supports reading TCP_MAXSEG, not setting it
                see: https://learn.microsoft.com/en-us/windows/win32/winsock/ipproto-tcp-socket-options
                and: https://learn.microsoft.com/en-us/windows/win32/api/winsock/nf-winsock-getsockopt
            */
            if (!(System.OperatingSystem.IsLinux() || System.OperatingSystem.IsMacOS() || System.OperatingSystem.IsFreeBSD()))
            {
                return;
            }

            try
            {
                const int IPPROTO_TCP = 6;
                const int TCP_MAXSEG = 2;
                const int IPV4_AND_TCP_HEADER_SIZE = 40;

                socket.SetRawSocketOption(IPPROTO_TCP, TCP_MAXSEG, BitConverter.GetBytes(mtu - IPV4_AND_TCP_HEADER_SIZE));
            }
            catch (SocketException ex)
            {
                Log.Warning("Failed to set the MTU of the server connection to {MTU}: {Message}", mtu, ex.Message);
            }
        }

        private async Task EnqueueDownload(string username, IPEndPoint endpoint, string filename)
        {
            Metrics.Enqueue.RequestsReceived.Inc(1);

            // it shouldn't be possible for us to be sharing any such files, as share paths are required to be absolute and rooted
            // if someone is requesting a file like this, something is either really wrong, or they are a bad actor
            if (FileSafety.ContainsTraversalSegments(filename))
            {
                Log.Warning("Suspicious attempt from user {Username} to enqueue a file containing unsafe path segments (one or more of path traversal characters '.' and '..'). Requested file: {File}", username, filename);
                throw new DownloadEnqueueException("File not shared.");
            }

            /*
                circuit breaker/failsafe:

                if it would take longer than three minutes to process this request based on the number of waiting requests
                and the average processing latency, reject the request automatically to alleviate pressure on the system.

                the requesting client will almost certainly consider any file for which it hasn't gotten confirmation
                in over a minute to be failed, over 3 minutes is a safety buffer.
            */
            if (EnqueueQueueDepth * CurrentEnqueueLatency > 180_000)
            {
                Metrics.Enqueue.RequestsDropped.Inc(1);
                throw new DownloadEnqueueException("Overwhelmed with requests; try again later.");
            }

            var stopwatch = new Stopwatch();
            var decisionStopwatch = new Stopwatch();

            SemaphoreSlim userSemaphore = null;
            Task userSemaphoreWaitTask;
            bool userSemaphoreAcquired = false;

            bool enqueueRequestsSemaphoreAcquired = false;

            try
            {
                if (Users.IsBlacklisted(username, endpoint.Address))
                {
                    Log.Information("Rejected enqueue request for blacklisted user {Username} ({IP})", username, endpoint.Address);
                    throw new DownloadEnqueueException("File not shared.");
                }

                /*
                    for limits to work properly (and to help alleviate strain from the db, make incoming requests 'fair' among competing users),
                    we need to ensure that we process only one request per user at a time.

                    it's important that we obtain the user semaphore FIRST (before the global semaphore) to prevent one user
                    from monopolizing the request queue; users must 'go to the back of the line' for each request

                    hopefully this process takes < 10ms on most systems, but on low-spec systems with high traffic, this
                    round-robin approach helps guarantee the best QoS for peers
                */
                Interlocked.Increment(ref EnqueueQueueDepth); // any request waiting on any semaphore counts

                try
                {
                    // obtain exclusive access over the user dictionary. if this blocks it'll only be for a few ns
                    // we should also only be holding it for a few ns per request
                    await UserEnqueueSemaphoreSyncRoot.WaitAsync();

                    try
                    {
                        // get the user's semaphore and START waiting; if we wait we'll tie up the sync root
                        userSemaphore = UserEnqueueSemaphores.GetOrAdd(username, new SemaphoreSlim(initialCount: 1, maxCount: 1));
                        userSemaphoreWaitTask = userSemaphore.WaitAsync();
                    }
                    finally
                    {
                        UserEnqueueSemaphoreSyncRoot.Release();
                    }

                    await userSemaphoreWaitTask;
                    userSemaphoreAcquired = true;

                    await GlobalEnqueueSemaphore.WaitAsync();
                    enqueueRequestsSemaphoreAcquired = true;
                }
                finally
                {
                    Interlocked.Decrement(ref EnqueueQueueDepth);
                    Metrics.Enqueue.CurrentQueueDepth.Set(EnqueueQueueDepth);
                }

                stopwatch.Start();

                // in order to properly determine if the requested file would exceed any limits, we need to know the size of the file
                // it helps, too, that this will tell us whether the file is even shared.
                (string Host, string Filename, long Size) resolved;

                try
                {
                    resolved = await Shares.ResolveFileAsync(filename);
                }
                catch (NotFoundException)
                {
                    throw new DownloadEnqueueException("File not shared.");
                }

                // get the user's group. this will be the name of the user's group, if they have been added to a
                // user defined group, or one of the built-ins; 'default', 'privileged', 'leecher', or 'blacklisted'
                var group = await Users.GetOrFetchGroupAsync(username);

                // privileged users aren't subject to limits (for now)
                // i'm putting this off because 1) limits are unique to slskd, so all other clients are "unlimited"
                // and 2) i can't figure out what the limits would be, if not unlimited. users should get some level
                // of control, but i'd need to figure out a lower bound
                if (string.Equals(group, PrivilegedGroup))
                {
                    Log.Debug("Limits bypassed for {Username} and {File}; user is privileged", username, filename);
                    await Transfers.Uploads.EnqueueAsync(username, filename);
                    return;
                }

                // we'll fall back to global limits for any limit that isn't set at the group level
                var global = Options.Transfers.Upload.Limits;

                // resolve the limits for this user's group.
                Options.TransfersOptions.LimitsOptions limits;

                if (Options.Transfers.Groups.UserDefined.TryGetValue(group, out var userDefinedOptions))
                {
                    limits = userDefinedOptions.Upload.Limits;
                }
                else
                {
                    limits = group switch
                    {
                        DefaultGroup => Options.Transfers.Groups.Default.Upload.Limits,
                        LeecherGroup => Options.Transfers.Groups.Leechers.Upload.Limits,
                        _ => Options.Transfers.Groups.Default.Upload.Limits, // that's weird! we'll just go with defaults..
                    };
                }

                bool IsNull(Options.TransfersOptions.LimitsOptions.Limits lim, Options.TransfersOptions.LimitsOptions.Limits global)
                    => (lim is null && global is null) || ((lim?.Files ?? global?.Files ?? lim?.Megabytes ?? global?.Megabytes ?? lim?.Failures ?? global?.Failures) is null);

                /*
                 * we have limits set, so now we have to fetch the data and compare to see if any would be hit if we allow this transfer to be enqueued.
                 * the strategy here is to summarize all uploads:
                 * 1) belonging to this user
                 * 2) that were started within the time period
                 * 3) that did not end due to an error (state includes errored, exception column is set)
                */
                (bool Files, bool Megabytes) OverLimits(
                    int files,
                    long bytes,
                    Options.TransfersOptions.LimitsOptions.Limits options,
                    Options.TransfersOptions.LimitsOptions.Limits defaults,
                    long size)
                {
                    var filesOver = false;
                    var megabytesOver = false;
                    var byteLimitInMegabytes = options?.Megabytes ?? defaults?.Megabytes;

                    if (byteLimitInMegabytes is not null && (bytes + size) > (byteLimitInMegabytes * 1000L * 1000L))
                    {
                        Log.Debug("Projected bytes {Bytes} exceeds limit {Limit}", bytes + size, byteLimitInMegabytes * 1000L * 1000L);
                        megabytesOver = true;
                    }

                    var fileLimit = options?.Files ?? defaults?.Files;

                    if (fileLimit is not null && (files + 1) > fileLimit)
                    {
                        Log.Debug("Projected file count {Files} exceeds limit {Limit}", files + 1, fileLimit);
                        filesOver = true;
                    }

                    return (filesOver, megabytesOver);
                }

                decisionStopwatch.Start();

                var stats = Transfers.Uploads.GetUserStatistics(username, DateTime.UtcNow);

                // start with the queue, since that should contain the fewest files and should be the least expensive to check
                // "queued" includes both queued and in progress; records with a null EndedAt property, which is guaranteed to be set
                // for terminal transfers.
                if (!IsNull(limits?.Queued, global?.Queued))
                {
                    var over = OverLimits(
                        files: stats.QueuedFiles,
                        bytes: stats.QueuedBytes,
                        options: limits?.Queued,
                        defaults: global?.Queued,
                        size: resolved.Size);

                    if (over.Files || over.Megabytes)
                    {
                        Log.Information("Rejected enqueue request for user {Username}: Queued limits exceeded", username);

                        // note: return exactly 'Too many files' or 'Too many megabytes' to ensure interop with other clients.
                        // these messages are retryable, while anything else is not
                        throw new DownloadEnqueueException($"Too many {(over.Megabytes ? "megabytes" : "files")}");
                    }
                }

                // start with weekly, as this is the most likely limit to be hit and we want to keep the work to a minimum
                // transfers that 'count' for the weekly limit are uploads that:
                // * started within the last week
                // * which have or have not ended (assuming queued files will complete)
                // * that were not errored
                if (!IsNull(limits?.Weekly, global?.Weekly))
                {
                    var failureLimit = limits?.Weekly?.Failures ?? global?.Weekly?.Failures;

                    if (failureLimit is not null && stats.WeeklyFailedFiles >= failureLimit)
                    {
                        Log.Information("Rejected enqueue request for user {Username}: Weekly failure limit met or exceeded", username);
                        throw new DownloadEnqueueException("Too many failed transfers this week");
                    }

                    var over = OverLimits(
                        files: stats.WeeklySucceededFiles,
                        bytes: stats.WeeklySucceededBytes,
                        options: limits?.Weekly,
                        defaults: global?.Weekly,
                        size: resolved.Size);

                    if (over.Files || over.Megabytes)
                    {
                        Log.Information("Rejected enqueue request for user {Username}: Weekly limits exceeded", username);
                        throw new DownloadEnqueueException($"Too many {(over.Files ? "files" : "megabytes")} this week");
                    }
                }

                // lastly, check daily limits. the criteria for this is the same as weekly, just looking over the previous day instead
                // of the previous 7.
                if (!IsNull(limits?.Daily, global?.Daily))
                {
                    var failureLimit = limits?.Daily?.Failures ?? global?.Daily?.Failures;

                    if (failureLimit is not null && stats.DailyFailedFiles >= failureLimit)
                    {
                        Log.Information("Rejected enqueue request for user {Username}: Daily failure limit met or exceeded", username);
                        throw new DownloadEnqueueException("Too many failed transfers today");
                    }

                    var over = OverLimits(
                        files: stats.DailySucceededFiles,
                        bytes: stats.DailySucceededBytes,
                        options: limits?.Daily,
                        defaults: global?.Daily,
                        size: resolved.Size);

                    if (over.Files || over.Megabytes)
                    {
                        Log.Information("Rejected enqueue request for user {Username}: Daily limits exceeded", username);
                        throw new DownloadEnqueueException($"Too many {(over.Files ? "files" : "megabytes")} today");
                    }
                }

                decisionStopwatch.Stop();

                await Transfers.Uploads.EnqueueAsync(username, filename);

                stopwatch.Stop();

                // we only report metrics for successes so that each value is guaranteed to include the enqueue latency
                Metrics.Enqueue.RequestsAccepted.Inc(1);
                Metrics.Enqueue.Latency.Observe(stopwatch.ElapsedMilliseconds);
                Metrics.Enqueue.CurrentLatency.Update(stopwatch.ElapsedMilliseconds);

                Interlocked.Exchange(ref CurrentEnqueueLatency, Metrics.Enqueue.CurrentLatency.Value);

                Log.Information("Enqueue of {Filename} to {Username} completed in {ElapsedOverall}ms, decision made in {ElapsedDecision}ms", filename, username, stopwatch.ElapsedMilliseconds, decisionStopwatch.ElapsedMilliseconds);
            }
            catch (DownloadEnqueueException)
            {
                Metrics.Enqueue.RequestsRejected.Inc(1);
                throw;
            }
            finally
            {
                if (decisionStopwatch.IsRunning)
                {
                    decisionStopwatch.Stop();
                }

                // decision latency is reported here so that we can track both successes and failures; they do the same
                // work so lumping them together gives us the clearest picture
                Metrics.Enqueue.DecisionLatency.Observe(decisionStopwatch.ElapsedMilliseconds);
                Metrics.Enqueue.CurrentDecisionLatency.Update(decisionStopwatch.ElapsedMilliseconds);

                if (userSemaphoreAcquired)
                {
                    userSemaphore.Release();
                }

                if (enqueueRequestsSemaphoreAcquired)
                {
                    GlobalEnqueueSemaphore.Release();
                }
            }
        }

        /// <summary>
        ///     Creates and returns an instances of <see cref="BrowseResponse"/> in response to a remote request.
        /// </summary>
        /// <param name="username">The username of the requesting user.</param>
        /// <param name="endpoint">The IP endpoint of the requesting user.</param>
        /// <returns>A Task resolving an IEnumerable of Soulseek.Directory.</returns>
        private async Task<BrowseResponse> BrowseResponseResolver(string username, IPEndPoint endpoint)
        {
            Metrics.Browse.RequestsReceived.Inc(1);

            if (Users.IsBlacklisted(username, endpoint.Address))
            {
                Log.Information("Returned empty browse listing for blacklisted user {Username} ({IP})", username, endpoint.Address);
                return new BrowseResponse();
            }

            try
            {
                var sw = new Stopwatch();
                sw.Start();

                BrowseResponse response = default;

                var cacheFilename = Path.Combine(Program.DataDirectory, "browse.cache");
                var cacheFileInfo = Files.ResolveFileInfo(cacheFilename);

                if (!cacheFileInfo.Exists)
                {
                    Log.Warning("Browse response not cached. Rebuilding...");
                    response = await CacheBrowseResponse();
                }
                else
                {
                    var stream = new FileStream(cacheFilename, FileMode.Open, FileAccess.Read);
                    response = new RawBrowseResponse(cacheFileInfo.Length, stream);
                }

                Log.Information("Sent browse response to {User}", username);

                sw.Stop();

                Metrics.Browse.ResponseLatency.Observe(sw.ElapsedMilliseconds);
                Metrics.Browse.CurrentResponseLatency.Update(sw.ElapsedMilliseconds);
                Metrics.Browse.ResponsesSent.Inc(1);

                return response;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to resolve browse response: {Message}", ex.Message);
                throw;
            }
        }

        private void Client_BrowseProgressUpdated(object sender, BrowseProgressUpdatedEventArgs args)
        {
            BrowseTracker.AddOrUpdate(args.Username, args);
        }

        private void Client_Connected(object sender, EventArgs e)
        {
            ConnectionWatchdog.Stop();
            Log.Information("Connected to the Soulseek server");

            EventBus.Raise(new SoulseekClientConnectedEvent());
        }

        private void Client_DiagnosticGenerated(object sender, DiagnosticEventArgs args)
        {
            static LogEventLevel TranslateLogLevel(DiagnosticLevel diagnosticLevel) => diagnosticLevel switch
            {
                DiagnosticLevel.Trace => LogEventLevel.Verbose,
                DiagnosticLevel.Debug => LogEventLevel.Debug,
                DiagnosticLevel.Info => LogEventLevel.Information,
                DiagnosticLevel.Warning => LogEventLevel.Warning,
                DiagnosticLevel.None => default,
                _ => default,
            };

            var source = sender.GetType().FullName;

            if (source.EndsWith("DistributedConnectionManager") && !Options.Soulseek.DistributedNetwork.Logging)
            {
                return;
            }

            var logger = Loggers.GetOrAdd(source, Log.ForContext("Context", "Soulseek").ForContext("SubContext", source));

            if (args.IncludesException && OptionsAtStartup.Debug)
            {
                logger.Write(TranslateLogLevel(args.Level), exception: args.Exception, "{@Message}", args.Message);
                return;
            }

            logger.Write(TranslateLogLevel(args.Level), "{@Message}", args.Message);
        }

        private void Client_Disconnected(object sender, SoulseekClientDisconnectedEventArgs args)
        {
            if (State.CurrentValue.PendingReconnect)
            {
                State.SetValue(state => state with { PendingReconnect = false });
            }

            if (args.Exception is ObjectDisposedException || args.Exception is ApplicationShutdownException)
            {
                Log.Information("Disconnected from the Soulseek server: the client is shutting down");
            }
            else if (args.Exception is IntentionalDisconnectException)
            {
                Log.Information("Disconnected from the Soulseek server: disconnected by the user");
            }
            else if (args.Exception is LoginRejectedException)
            {
                Log.Error("Disconnected from the Soulseek server: invalid username or password");
            }
            else if (args.Exception is KickedFromServerException)
            {
                Log.Error("Disconnected from the Soulseek server: another client logged in using the same username");
            }
            else if (args.Exception is VPNClientException)
            {
                Log.Error("Disconnected from the Soulseek server; VPN is required and the VPN client has gone down");
                ConnectionWatchdog.Start();
            }
            else
            {
                Log.Error("Disconnected from the Soulseek server: {Message}", args.Exception?.Message ?? args.Message);
                ConnectionWatchdog.Start();
            }

            EventBus.Raise(new SoulseekClientDisconnectedEvent()
            {
                Message = args.Message,
                Exception = args.Exception,
            });
        }

        private async Task RefreshUserStatistics(bool force = false)
        {
            if (force || !Cache.TryGetValue(CacheKeys.UserStatisticsToken, out _))
            {
                var stats = await Client.GetUserStatisticsAsync(Client.Username);
                var privileges = await Client.GetPrivilegesAsync();

                State.SetValue(state => state with
                {
                    User = state.User with
                    {
                        Statistics = stats.ToUserStatisticsState(),
                        Privileges = new UserPrivilegeState()
                        {
                            IsPrivileged = privileges > 0,
                            PrivilegesRemaining = privileges,
                        },
                    },
                });

                Cache.Set(CacheKeys.UserStatisticsToken, true, TimeSpan.FromHours(4));
            }
        }

        private async void Client_LoggedIn(object sender, EventArgs e)
        {
            Log.Information("Logged in to the Soulseek server as {Username}", Client.Username);

            try
            {
                // send whatever counts we have currently. we'll probably connect before the cache is primed, so these will be zero
                // initially, but we'll update them when the cache is filled.
                await Client.SetSharedCountsAsync(State.CurrentValue.Shares.Directories, State.CurrentValue.Shares.Files);

                // send interests
                if (Options.Soulseek.Likes.Any() || Options.Soulseek.Dislikes.Any())
                {
                    Log.Information("Broadcasting user interests to Soulseek network...");
                    await Client.SetInterestsAsync(Options.Soulseek.Likes, Options.Soulseek.Dislikes);
                }

                // fetch our average upload speed from the server, so we can provide it along with search results
                await RefreshUserStatistics(force: true);

                // we previously saved a list of all of the download ids that were active at the previous shutdown; fetch the latest
                // record for those transfers from the db and ensure they haven't been removed from the UI while the application was offline
                // the user doesn't want those transfers anymore and we don't want to add them back.
                var resumableDownloads = Transfers.Downloads.List(t => !t.Removed && ActiveDownloadIdsAtPreviousShutdown.Contains(t.Id));

                if (resumableDownloads.Any())
                {
                    Log.Information("Attempting to re-enqueue previously active downloads...");

                    var groups = resumableDownloads.GroupBy(d => d.Username);

                    // re-request downloads. we use a try/catch here because there's a very good chance that the other user is offline.
                    foreach (var group in groups)
                    {
                        var username = group.Key;
                        var files = group.Select(f => (f.Filename, f.Size));

                        try
                        {
                            await Transfers.Downloads.EnqueueAsync(username, files);
                        }
                        catch (Exception ex)
                        {
                            Log.Warning("Failed to re-enqueue {Count} file(s) from {Username}: {Message}", files.Count(), username, ex.Message);
                        }
                    }
                }

                // clear the ids we saved at startup; we don't want to re-request these again if the connection is cycled
                ActiveDownloadIdsAtPreviousShutdown = [];
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to execute post-login actions");
            }
        }


        private void Client_PrivateMessageReceived(object sender, PrivateMessageReceivedEventArgs args)
        {
            if (Users.IsBlacklisted(args.Username))
            {
                Log.Debug("Ignored private message from blacklisted user {Username}: {Message}", args.Username, args.Message);
                return;
            }
            else
            {
                // todo: raise blacklisted message event?
            }

            Messaging.Conversations.HandleMessageAsync(args.Username, PrivateMessage.FromEventArgs(args));

            if (Options.Integrations.Pushbullet.Enabled && !args.Replayed)
            {
                _ = Pushbullet.PushAsync($"Private Message from {args.Username}", args.Username, args.Message);
            }
        }

        private void Client_RoomMessageReceived(object sender, RoomMessageReceivedEventArgs args)
        {
            // note: this event is also subscribed in the RoomService class
            // this handler is only used for pushbullet.
            // todo: refactor pushbullet so that it uses events
            if (Users.IsBlacklisted(args.Username))
            {
                return;
            }

            var message = RoomMessage.FromEventArgs(args, DateTime.UtcNow);

            if (Options.Integrations.Pushbullet.Enabled && message.Message.Contains(Client.Username))
            {
                _ = Pushbullet.PushAsync($"Room Mention by {message.Username} in {message.RoomName}", message.RoomName, message.Message);
            }
        }

        private void Client_StateChanged(object sender, SoulseekClientStateChangedEventArgs e)
        {
            State.SetValue(state => state with
            {
                Server = state.Server with
                {
                    Address = Client.State.HasFlag(SoulseekClientStates.Disconnected) ? null : Client.Address,
                    IPEndPoint = Client.State.HasFlag(SoulseekClientStates.Disconnected) ? default : Client.IPEndPoint,
                    State = Client.State,
                },
                User = state.User with
                {
                    Username = Client.Username,
                },
            });
        }

        private void Client_DistributedNetworkStateChanged(object sender, DistributedNetworkInfo e)
        {
            State.SetValue(state => state with
            {
                DistributedNetwork = new DistributedNetworkState()
                {
                    BranchLevel = e.BranchLevel,
                    BranchRoot = e.BranchRoot,
                    CanAcceptChildren = e.CanAcceptChildren,
                    ChildLimit = e.ChildLimit,
                    Children = e.Children.Select(c => c.Username).ToList().AsReadOnly(),
                    HasParent = e.HasParent,
                    IsBranchRoot = e.IsBranchRoot,
                    Parent = e.Parent.Username,
                },
            });

            Metrics.DistributedNetwork.HasParent.Set(e.HasParent ? 1 : 0);
            Metrics.DistributedNetwork.BranchLevel.Set(e.BranchLevel);
            Metrics.DistributedNetwork.ChildLimit.Set(e.ChildLimit);
            Metrics.DistributedNetwork.Children.Set(e.Children.Count);
        }

        private void Clock_EveryMinute(object sender, ClockEventArgs e)
        {
            Metrics.DistributedNetwork.BroadcastLatency.Observe(Client.DistributedNetwork.AverageBroadcastLatency ?? 0);
            Metrics.DistributedNetwork.CurrentBroadcastLatency.Set(Client.DistributedNetwork.AverageBroadcastLatency ?? 0);

            _ = Task.Run(() => CleanupUserEnqueueSemaphoresAsync())
                .ContinueWith(task => Log.Error(task.Exception, "Failed to clean up user enqueue semaphore(s): {Message}", task.Exception?.Message), TaskContinuationOptions.OnlyOnFaulted);
        }

        private void Clock_EveryThirtySeconds(object sender, ClockEventArgs e)
        {
            State.SetValue(state => state with
            {
                Health = state.Health with
                {
                    Search = state.Health.Search with
                    {
                        Incoming = state.Health.Search.Incoming with
                        {
                            Latency = Metrics.Search.Incoming.CurrentResponseLatency.Value,
                            QueueDepth = IncomingSearchRequestQueueDepth,
                            DropRate = Metrics.Search.Incoming.CurrentRequestDropRate.Count,
                        },
                    },
                },
            });
        }

        private void Clock_EveryFiveMinutes(object sender, ClockEventArgs e)
        {
            _ = Task.Run(() => PruneSearches());
            _ = Task.Run(() => PruneTransfers());
        }

        private void Clock_EveryThirtyMinutes(object sender, ClockEventArgs e)
        {
            _ = Task.Run(() => PruneFiles());
        }

        private void Clock_EveryHour(object sender, ClockEventArgs e)
        {
            _ = Task.Run(() => MaybeRescanShares());
        }

        private async Task MaybeRescanShares()
        {
            // ignore this if we're already scanning. there are multiple safeguards using
            // SemaphoreSlim later in the call chain if we manage to slip by somehow, though
            if (Shares.StateMonitor.CurrentValue.Scanning)
            {
                return;
            }

            var ttl = Options.Shares.Cache.Retention;

            // no configured TTL; never re-scan automatically
            if (!ttl.HasValue)
            {
                return;
            }

            // "x minutes ago"
            var cutoffTimestamp = DateTimeOffset.UtcNow
                .AddMinutes(-ttl.Value)
                .ToUnixTimeMilliseconds();

            // get a list of all scans that 1) started after our cutoff timestamp
            var scansInRange = await Shares.ListScansAsync(startedAtOrAfter: cutoffTimestamp);

            // 2) that succeeded (have a valid EndedAt)
            // and 3) have not been marked suspect
            // if there's no scan that meets all 3 criteria, try to re-scan
            if (!scansInRange.Any(s => s.EndedAt is not null && !s.Suspect))
            {
                Log.Information("Beginning scheduled re-scan of shares (previous scan is older than {Minutes} minutes)", ttl);

                // fire and forget. if something slips through the underlying logic will log.
                _ = Task.Run(() => Shares.ScanAsync());
            }
        }

        private void PruneFiles()
        {
            void PruneDirectory(int? age, string directory)
            {
                try
                {
                    if (!age.HasValue)
                    {
                        return;
                    }

                    Log.Debug("Pruning files older than {Age} minutes from {Directory}", age, directory);

                    var options = new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                        RecurseSubdirectories = true,
                    };

                    var fileInfo = new DirectoryInfo(directory)
                        .EnumerateFiles("*", options)
                        .Where(file =>
                        {
                            try
                            {
                                return file.LastWriteTimeUtc <= DateTime.UtcNow.AddMinutes(-age.Value);
                            }
                            catch (Exception ex)
                            {
                                Log.Warning(ex, "Failed to access file {File} during pruning: {Message}", file.Name, ex.Message);
                                return false;
                            }
                        });

                    int errorCount = 0;
                    int fileCount = 0;

                    foreach (var file in fileInfo)
                    {
                        try
                        {
                            file.Delete();
                            fileCount++;
                        }
                        catch (Exception ex)
                        {
                            errorCount++;
                            Log.Warning(ex, "Failed to prune file {File}: {Message}", file, ex.Message);
                        }
                    }

                    Log.Debug("Pruning complete. Deleted: {Deleted}, Errors: {Errors}", fileCount, errorCount);
                }
                catch (Exception ex)
                {
                    Log.Error("Failed to prune files in directory {Directory}: {Message}", directory, ex.Message);
                }
            }

            PruneDirectory(age: Options.Retention.Files.Incomplete, directory: Options.Directories.Incomplete);
            PruneDirectory(age: Options.Retention.Files.Complete, directory: Options.Directories.Downloads);
        }

        private void PruneTransfers()
        {
            var options = OptionsMonitor.CurrentValue.Retention;

            void PruneUpload(int? age, params TransferStates[] states)
            {
                if (age.HasValue)
                {
                    Transfers.Uploads.Prune(age.Value, [.. states.Select(s => TransferStates.Completed | s)]);
                }
            }

            void PruneDownload(int? age, params TransferStates[] states)
            {
                if (age.HasValue)
                {
                    Transfers.Downloads.Prune(age.Value, [.. states.Select(s => TransferStates.Completed | s)]);
                }
            }

            try
            {
                PruneUpload(options.Transfers.Upload.Succeeded, TransferStates.Succeeded);
                PruneUpload(options.Transfers.Upload.Cancelled, TransferStates.Cancelled);
                PruneUpload(options.Transfers.Upload.Errored, TransferStates.Errored, TransferStates.Aborted, TransferStates.Rejected, TransferStates.TimedOut);
                PruneUpload(options.Transfers.Upload.Failed, [.. TransferStateCategories.Failed]);

                PruneDownload(options.Transfers.Download.Succeeded, TransferStates.Succeeded);
                PruneDownload(options.Transfers.Download.Cancelled, TransferStates.Cancelled);
                PruneDownload(options.Transfers.Download.Errored, TransferStates.Errored, TransferStates.Aborted, TransferStates.TimedOut);
                PruneDownload(options.Transfers.Download.Failed, [.. TransferStateCategories.Failed]);
            }
            catch
            {
                Log.Error("Encountered one or more errors while pruning transfers");
            }
        }

        private async Task PruneSearches()
        {
            var age = OptionsMonitor.CurrentValue.Retention.Search;

            if (age.HasValue)
            {
                try
                {
                    var pruned = await Search.PruneAsync(age.Value);
                }
                catch
                {
                    Log.Error("Encountered one or more errors while pruning searches");
                }
            }
        }

        private void Client_ExcludedSearchPhrasesReceived(object sender, IReadOnlyCollection<string> e)
        {
            Log.Debug("Excluded search phrases: {Phrases}", string.Join(", ", e));
            ExcludedSearchPhrases = e.ToList();
        }

        private void Client_TransferProgressUpdated(object sender, TransferProgressUpdatedEventArgs args)
        {
            // no-op. this is really verbose, use for troubleshooting.
        }

        private void Client_TransferStateChanged(object sender, TransferStateChangedEventArgs args)
        {
            var xfer = args.Transfer;
            var direction = xfer.Direction.ToString().ToUpper();
            var user = xfer.Username;
            var file = Path.GetFileName(xfer.Filename);
            var oldState = args.PreviousState;
            var state = xfer.State;

            var completed = xfer.State.HasFlag(TransferStates.Completed);

            Log.Information($"[{direction}] [{user}/{file}] {oldState} => {state}{(completed ? $" ({xfer.BytesTransferred}/{xfer.Size} = {xfer.PercentComplete}%) @ {xfer.AverageSpeed.SizeSuffix()}/s" : string.Empty)}");

            if (xfer.Direction == TransferDirection.Upload && xfer.State.HasFlag(TransferStates.Completed | TransferStates.Succeeded) && args.Transfer.AverageSpeed > 0)
            {
                try
                {
                    _ = Client.SendUploadSpeedAsync(Convert.ToInt32(Math.Ceiling(args.Transfer.AverageSpeed)));
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to report upload speed");
                }
            }
        }

        private void Client_UserStatusChanged(object sender, UserStatus args)
        {
            // todo: react to watched user status changes
        }

        private Task<int?> PlaceInQueueResolver(string username, IPEndPoint endpoint, string filename)
        {
            if (Users.IsBlacklisted(username, endpoint.Address))
            {
                Log.Information("Returned no place in queue for blacklisted user {Username} ({IP})", username, endpoint.Address);
                return Task.FromResult<int?>(null);
            }

            try
            {
                var upload = Transfers.Uploads.Query(q =>
                    q
                        .Where(t => t.Username == username && t.Filename == filename && t.EnqueuedAt != null)
                        .OrderByDescending(t => t.EnqueuedAt)
                        .Take(1),
                    includeRemoved: false)
                    .FirstOrDefault();

                // transfer might not be in the queue, or might not exist at all
                if (upload is null)
                {
                    return Task.FromResult<int?>(null);
                }

                var place = Transfers.Uploads.Queue.EstimatePosition(upload);
                return Task.FromResult((int?)place);
            }
            catch (NotFoundException) // transfer is not in the queue
            {
                return Task.FromResult<int?>(null);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to estimate place in queue for {Filename} requested by {Username}", filename, username);
                throw;
            }
        }

        /// <summary>
        ///     Creates and returns a <see cref="Soulseek.Directory"/> in response to a remote request.
        /// </summary>
        /// <param name="username">The username of the requesting user.</param>
        /// <param name="endpoint">The IP endpoint of the requesting user.</param>
        /// <param name="token">The unique token for the request, supplied by the requesting user.</param>
        /// <param name="directory">The requested directory.</param>
        /// <returns>A Task resolving an instance of Soulseek.Directory containing the contents of the requested directory.</returns>
        private async Task<IEnumerable<Soulseek.Directory>> DirectoryContentsResponseResolver(string username, IPEndPoint endpoint, int token, string directory)
        {
            // we shouldn't be sharing any files with these segments because shares are required to be absolute and rooted
            // if we see this, something has either gone really wrong, or someone is trying something funny
            if (FileSafety.ContainsTraversalSegments(directory))
            {
                Log.Warning("Suspicious attempt from user {Username} to list a directory containing unsafe path segments (one or more of path traversal characters '.' and '..'). Requested file: {File}", username, directory);
                return [];
            }

            if (string.IsNullOrWhiteSpace(directory))
            {
                Log.Debug("Returned empty directory listing for user {Username}; requested directory name was empty", username);
                return [new Soulseek.Directory(directory)];
            }

            if (Users.IsBlacklisted(username, endpoint.Address))
            {
                Log.Information("Returned empty directory listing for blacklisted user {Username} ({IP})", username, endpoint.Address);
                return [new Soulseek.Directory(directory)];
            }

            try
            {
                var dir = await Shares.ListDirectoryAsync(directory);
                return [dir];
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to resolve directory contents: {Message}", ex.Message);
                throw;
            }
        }

        private async Task OptionsMonitor_OnChange(Options newOptions)
        {
            // this code is known to fire more than once per update. i'm not sure whether these might be executed concurrently.
            // lock to be safe, because we need to accurately track the last value of Options for diffing purposes. threading
            // shenanigans here could lead to missed updates.
            await OptionsSyncRoot.WaitAsync();

            Log.Debug("OptionsMonitor OnChange Invoked");

            try
            {
                var pendingRestart = false;
                var pendingReconnect = false;
                var soulseekRequiresReconnect = false;

                var diff = PreviousOptions.DiffWith(newOptions);

                // don't react to duplicate/no-change events https://github.com/slskd/slskd/issues/126
                if (!diff.Any())
                {
                    Log.Debug("Diff of previous and new options is the same; nothing to do");
                    return;
                }

                Log.Debug("Diff of previous and new options contains {Count} changed properties: {Properties}", diff.Count(), diff.Select(p => p.FQN));

                foreach (var (property, fqn, left, right) in diff)
                {
                    static bool HasAttribute<T>(PropertyInfo property) => property?.CustomAttributes.Any(a => a.AttributeType == typeof(T)) ?? false;

                    var requiresRestart = HasAttribute<RequiresRestartAttribute>(property);
                    var requiresReconnect = HasAttribute<RequiresReconnectAttribute>(property);

                    Log.Debug($"{fqn} changed from '{left.ToJson() ?? "<null>"}' to '{right.ToJson() ?? "<null>"}'{(requiresRestart ? ". Restart required to take effect." : string.Empty)}{(requiresReconnect ? "; Reconnect required to take effect." : string.Empty)}");

                    pendingRestart |= requiresRestart;
                    pendingReconnect |= requiresReconnect;
                }

                if (PreviousOptions.Shares.Directories.Except(newOptions.Shares.Directories).Any()
                    || newOptions.Shares.Directories.Except(PreviousOptions.Shares.Directories).Any())
                {
                    State.SetValue(state => state with { Shares = state.Shares with { ScanPending = true } });
                    Log.Information("Shared directory configuration changed.  Shares must be re-scanned for changes to take effect.");
                }

                if (PreviousOptions.Shares.Filters.Except(newOptions.Shares.Filters).Any()
                    || newOptions.Shares.Filters.Except(PreviousOptions.Shares.Filters).Any())
                {
                    State.SetValue(state => state with { Shares = state.Shares with { ScanPending = true } });
                    Log.Information("File filter configuration changed.  Shares must be re-scanned for changes to take effect.");
                }

                if (PreviousOptions.Filters.Search.Request.Except(newOptions.Filters.Search.Request).Any()
                    || newOptions.Filters.Search.Request.Except(PreviousOptions.Filters.Search.Request).Any())
                {
                    var regexOptions = RegexOptions.Compiled;

                    if (!Flags.CaseSensitiveRegEx)
                    {
                        regexOptions |= RegexOptions.IgnoreCase;
                    }

                    CompiledSearchRequestFilters = newOptions.Filters.Search.Request
                        .Select(f => new Regex(f, regexOptions))
                        .ToList()
                        .AsReadOnly();

                    Log.Information("Updated and re-compiled search response filters");
                }

                if (PreviousOptions.Rooms.Except(newOptions.Rooms).Any()
                    || newOptions.Rooms.Except(PreviousOptions.Rooms).Any())
                {
                    Log.Information("Room configuration changed.  Joining any newly added rooms.");
                    _ = RoomService.TryJoinAsync(newOptions.Rooms);
                }

                // determine whether any Soulseek options changed. if so, we need to construct a patch and invoke ReconfigureOptionsAsync().
                var slskDiff = PreviousOptions.Soulseek.DiffWith(newOptions.Soulseek);

                // determine whether any global upload or download options changed
                var transfersUploadDiff = PreviousOptions.Transfers.Upload.DiffWith(newOptions.Transfers.Upload);
                var transfersDownloadDiff = PreviousOptions.Transfers.Download.DiffWith(newOptions.Transfers.Download);

                if (slskDiff.Any() || transfersUploadDiff.Any() || transfersDownloadDiff.Any())
                {
                    var old = PreviousOptions.Soulseek;
                    var update = newOptions.Soulseek;

                    Log.Debug("Soulseek options changed from {Previous} to {Current}", old.ToJson(), update.ToJson());

                    // determine whether any Connection options changed. if so, replace the whole object. Soulseek.NET doesn't
                    // offer a way to patch parts of connection options. the updates only affect new connections, so a partial
                    // patch doesn't make a lot of sense anyway.
                    var connectionDiff = old.Connection.DiffWith(update.Connection);

                    ConnectionOptions connectionPatch = null;
                    ConnectionOptions serverPatch = null;
                    ConnectionOptions distributedPatch = null;
                    ConnectionOptions transferPatch = null;

                    if (connectionDiff.Any())
                    {
                        var connection = update.Connection;

                        ProxyOptions proxyPatch = null;

                        if (connection.Proxy.Enabled)
                        {
                            proxyPatch = new ProxyOptions(
                                address: connection.Proxy.Address,
                                port: connection.Proxy.Port.Value,
                                username: connection.Proxy.Username,
                                password: connection.Proxy.Password);
                        }

                        connectionPatch = new ConnectionOptions(
                            readBufferSize: connection.Buffer.Read,
                            writeBufferSize: connection.Buffer.Write,
                            writeQueueSize: connection.Buffer.WriteQueue,
                            connectTimeout: connection.Timeout.Connect,
                            inactivityTimeout: connection.Timeout.Inactivity,
                            proxyOptions: proxyPatch);

                        serverPatch = connectionPatch.With(
                            inactivityTimeout: -1, // don't disconnect due to inactivity
                            configureSocket: socket =>
                            {
                                ConfigureSocketKeepaliveOptions(socket, options: connection);

                                if (connection.Mtu.HasValue)
                                {
                                    ConfigureSocketMtu(socket, connection.Mtu.Value);
                                }
                            });

                        distributedPatch = connectionPatch.With(
                            writeQueueSize: connection.Buffer.WriteQueue, // write queue set to keep distributed children from impacting performance
                            configureSocket: socket => ConfigureSocketKeepaliveOptions(socket, options: connection));

                        transferPatch = connectionPatch.With(
                            readBufferSize: OptionsAtStartup.Soulseek.Connection.Buffer.Transfer,
                            writeBufferSize: OptionsAtStartup.Soulseek.Connection.Buffer.Transfer,
                            inactivityTimeout: connection.Timeout.Transfer);
                    }

                    var patch = new SoulseekClientOptionsPatch(
                        listenIPAddress: old.ListenIpAddress == update.ListenIpAddress ? null : IPAddress.Parse(update.ListenIpAddress),
                        listenPort: old.ListenPort == update.ListenPort ? null : update.ListenPort,
                        enableDistributedNetwork: old.DistributedNetwork.Disabled == update.DistributedNetwork.Disabled ? null : !update.DistributedNetwork.Disabled,
                        distributedChildLimit: old.DistributedNetwork.ChildLimit == update.DistributedNetwork.ChildLimit ? null : update.DistributedNetwork.ChildLimit,
                        acceptDistributedChildren: old.DistributedNetwork.DisableChildren == update.DistributedNetwork.DisableChildren ? null : !update.DistributedNetwork.DisableChildren,
                        maximumUploadSpeed: newOptions.Transfers.Upload.SpeedLimit,
                        maximumDownloadSpeed: newOptions.Transfers.Download.SpeedLimit,
                        serverConnectionOptions: serverPatch,
                        peerConnectionOptions: connectionPatch,
                        transferConnectionOptions: transferPatch,
                        incomingConnectionOptions: connectionPatch,
                        distributedConnectionOptions: distributedPatch);

                    soulseekRequiresReconnect = await Client.ReconfigureOptionsAsync(patch);
                }

                // require a reconnect if the client is connected and any options marked [RequiresReconnect] changed, OR if the
                // call to reconfigure the client requires a reconnect
                if ((Client.State.HasFlag(SoulseekClientStates.Connected) && pendingReconnect) || soulseekRequiresReconnect)
                {
                    State.SetValue(state => state with { PendingReconnect = true });
                    Log.Information("One or more updated Soulseek options requires the client to be disconnected, then reconnected to the network to take effect.");
                }

                if (pendingRestart)
                {
                    State.SetValue(state => state with { PendingRestart = true });
                    Log.Information("One or more updated options requires an application restart to take effect.");
                }

                PreviousOptions = newOptions;
                _ = ApplicationHub.BroadcastOptionsAsync(newOptions);

                Log.Information("Options updated successfully.");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to apply option update: {Message}", ex.Message);
            }
            finally
            {
                OptionsSyncRoot.Release();
            }
        }

        /// <summary>
        ///     Creates and returns a <see cref="Response"/> in response to the given <paramref name="query"/>.
        /// </summary>
        /// <param name="username">The username of the requesting user.</param>
        /// <param name="token">The search token.</param>
        /// <param name="query">The search query.</param>
        /// <returns>A Task resolving a SearchResponse, or null.</returns>
        private async Task<SearchResponse> SearchResponseResolver(string username, int token, SearchQuery query)
        {
            Metrics.Search.Incoming.RequestsReceived.Inc(1);
            Metrics.Search.Incoming.CurrentRequestReceiveRate.CountUp(1);

            /*
                if the host is struggling to process incoming search results in a timely manner, requests will back up
                behind the SearchResponseSemaphore, potentially infinitely until the application runs out of memory and
                crashes.

                to prevent this from happening we must count the number of waiting requests in SearchResponseQueueDepth,
                and if that count exceeds the configured CircuitBreaker, we drop the search request and don't attempt
                to resolve a response.

                search requests arrive very consistently at a rate of about 30 per second, so we have about ~33 milliseconds
                to process each request on average before we get into trouble.
            */
            if (IncomingSearchRequestQueueDepth > OptionsMonitor.CurrentValue.Throttling.Search.Incoming.CircuitBreaker)
            {
                Metrics.Search.Incoming.RequestsDropped.Inc(1);
                Metrics.Search.Incoming.CurrentRequestDropRate.CountUp(1);

                return null;
            }

            Interlocked.Increment(ref IncomingSearchRequestQueueDepth);

            try
            {
                await IncomingSearchRequestSemaphore.WaitAsync();
            }
            finally
            {
                Interlocked.Decrement(ref IncomingSearchRequestQueueDepth);
                Metrics.Search.Incoming.CurrentRequestQueueDepth.Set(IncomingSearchRequestQueueDepth);
            }

            try
            {
                var sw = new Stopwatch();
                sw.Start();

                // opportunistically try and avoid performing the search if we have a cached blacklisted value, otherwise
                // hold off on computing it and filling the cache until we have the user's IP
                if (Users.IsBlacklisted(username, bypassCache: false))
                {
                    return null;
                }

                if (CompiledSearchRequestFilters.Any(filter => filter.IsMatch(query.SearchText)))
                {
                    return null;
                }

                // sometimes clients send search queries consisting only of exclusions; drop them.
                // no other clients send search results for these, even though it is technically possible.
                if (query.Terms.Count == 0)
                {
                    return null;
                }

                var filterLatency = sw.ElapsedMilliseconds;
                Metrics.Search.Incoming.Filter.Latency.Observe(filterLatency);
                Metrics.Search.Incoming.Filter.CurrentLatency.Update(filterLatency);

                try
                {
                    // append the list of excluded search phrases supplied by the server
                    // see https://github.com/jpdillingham/Soulseek.NET/issues/803
                    var queryWithExclusionsApplied = new SearchQuery(terms: query.Terms, exclusions: query.Exclusions.Concat(ExcludedSearchPhrases).Distinct());

                    var results = await Shares.SearchAsync(queryWithExclusionsApplied, limit: OptionsMonitor.CurrentValue.Throttling.Search.Incoming.ResponseFileLimit);

                    var queryLatency = sw.ElapsedMilliseconds - filterLatency;
                    Metrics.Search.Incoming.Query.Latency.Observe(queryLatency);
                    Metrics.Search.Incoming.Query.CurrentLatency.Update(queryLatency);

                    SearchResponse response = null;

                    if (results.Any())
                    {
                        // fetch the user's IP address so that we can check whether it's blacklisted.
                        // it's unfortunate that we have to do this to get the IP, but we have to do it
                        // anyway to send the results, and the information is cached. whether we do it here
                        // or Soulseek.NET does it under the hood doesn't really matter.
                        try
                        {
                            var endpoint = await Client.GetUserEndPointAsync(username);

                            if (Users.IsBlacklisted(username, endpoint.Address))
                            {
                                return null;
                            }
                        }
                        catch (Soulseek.UserOfflineException)
                        {
                            return null;
                        }

                        // make sure our average speed (as reported by the server) is reasonably up to date
                        // we do this because we send the information along with the search response
                        await RefreshUserStatistics();

                        // note: the following uses cached user data to determine group, so if the user's data
                        // isn't cached they may get a forecast based on the wrong group.  this is a hot path though,
                        // and we don't want to incur the massive penalties that would caching data for each request.
                        var (groupName, totalSlots, freeSlots, forecastedPosition) = Transfers.Uploads.Queue.ForecastPosition(username);

                        Log.Debug("Sending search response with {Count} files to {Username} for query '{Query}'", results.Count(), username, query.SearchText);

                        response = new SearchResponse(
                            Client.Username,
                            token,
                            uploadSpeed: State.CurrentValue.User.Statistics.AverageSpeed,
                            hasFreeUploadSlot: freeSlots > 0,
                            queueLength: forecastedPosition,
                            fileList: results);
                    }

                    sw.Stop();

                    Metrics.Search.Incoming.ResponseLatency.Observe(sw.ElapsedMilliseconds);
                    Metrics.Search.Incoming.CurrentResponseLatency.Update(sw.ElapsedMilliseconds);

                    if (response is not null)
                    {
                        Metrics.Search.Incoming.ResponsesSent.Inc(1);
                        Metrics.Search.Incoming.CurrentResponseSendRate.CountUp(1);
                    }

                    // if no results, either return null or an instance of SearchResponse with a fileList of length 0 in either case, no
                    // response will be sent to the requestor.
                    return response;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to resolve search response: {Message}", ex.Message);
                    throw;
                }
            }
            finally
            {
                IncomingSearchRequestSemaphore.Release();
            }
        }

        private void ShareState_OnChange((ShareState Previous, ShareState Current) state)
        {
            var (previous, current) = state;
            bool rebuildBrowseCache = false;

            if (!previous.Scanning && current.Scanning)
            {
                // the scan is starting. update the application state without manipulation
                SharesRefreshStarted = DateTime.UtcNow;

                State.SetValue(s => s with { Shares = current });

                Log.Information("Share scan started");
            }
            else if (previous.Scanning && !current.Scanning)
            {
                // the scan is finishing. update the application state without manipulation...
                State.SetValue(s => s with { Shares = current });

                if (current.Faulted)
                {
                    Log.Error("Failed to scan shares.");
                }
                else
                {
                    // ...but if it completed successfully, immediately update again to lower the pending flag
                    State.SetValue(state => state with { Shares = state.Shares with { ScanPending = false } });
                    Log.Information("Shares scanned successfully. Found {Directories} directories and {Files} files in {Duration}ms", current.Directories, current.Files, (DateTime.UtcNow - SharesRefreshStarted).TotalMilliseconds);

                    SharesRefreshStarted = default;

                    if (Client.State.HasFlag(SoulseekClientStates.Connected | SoulseekClientStates.LoggedIn))
                    {
                        _ = Task.Run(async () =>
                        {
                            await Client.SetSharedCountsAsync(State.CurrentValue.Shares.Directories, State.CurrentValue.Shares.Files);
                            await RefreshUserStatistics(force: true);
                        });
                    }
                }
            }
            else if (!previous.Ready && current.Ready)
            {
                // the share transitioned into ready without completing a scan; it was loaded from disk
                // this will (or should) also be true when the scan completes, which is why the code is using an else if here,
                // but only if it happens without a corresponding lowering of the scanning flag do we want to execute this.
                State.SetValue(state => state with { Shares = current with { ScanPending = false } });
                Log.Information("Share cache loaded from disk successfully. Sharing {Directories} directories and {Files} files", current.Directories, current.Files);
                rebuildBrowseCache = true;
            }
            else
            {
                // the scan is neither starting nor finishing; this is a status update of some sort,
                // not a state change. we want to clamp the frequency of these during a scan to avoid overwhelming clients,
                // only update if the progress has changed by at least 1%.
                var lastProgress = Math.Round(previous.ScanProgress * 100);
                var currentProgress = Math.Round(current.ScanProgress * 100);

                if (lastProgress != currentProgress && Math.Round(currentProgress, 0) % 1d == 0)
                {
                    State.SetValue(s => s with { Shares = current });
                    Log.Information("Scanned {Percent}% of shared directories. Found {Files} files so far.", currentProgress, current.Files);
                }
            }

            // if the host configuration changed, update *just* the hosts to avoid stepping on anything that might
            // have also happened above. a change in hosts will invalidate the cache, so do that too.
            if (previous.Hosts.ToJson() != current.Hosts.ToJson())
            {
                State.SetValue(state => state with
                {
                    Shares = state.Shares with
                    {
                        Hosts = current.Hosts,
                        Directories = current.Directories,
                        Files = current.Files,
                    },
                });

                rebuildBrowseCache = true;
            }

            // if a scan just completed successfully (but not failed!), shares were loaded from disk, or
            // host configuration changed, rebuild caches and upload shares to the network controller (if connected)
            if (rebuildBrowseCache)
            {
                _ = CacheBrowseResponse();
                _ = Relay.Client.SynchronizeAsync();
            }
        }

        private async Task<BrowseResponse> CacheBrowseResponse()
        {
            try
            {
                var sw = new Stopwatch();
                sw.Start();

                var directories = await Shares.BrowseAsync();
                var response = new BrowseResponse(directories);
                var temp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
                var destination = Path.Combine(Program.DataDirectory, "browse.cache");

                Log.Information("Warming browse response cache...");
                await System.IO.File.WriteAllBytesAsync(temp, response.ToByteArray());

                Log.Debug("Saved cache to temp file {File}", temp);

                System.IO.File.Move(temp, destination, overwrite: true);

                sw.Stop();
                Log.Information("Browse response cached successfully in {Duration}ms", sw.ElapsedMilliseconds);
                return response;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error caching browse response: {Message}", ex.Message);
                throw;
            }
        }

        private void State_OnChange((State Previous, State Current) state)
        {
            _ = ApplicationHub.BroadcastStateAsync(state.Current);
        }

        /// <summary>
        ///     Creates and returns a <see cref="UserInfo"/> object in response to a remote request.
        /// </summary>
        /// <param name="username">The username of the requesting user.</param>
        /// <param name="endpoint">The IP endpoint of the requesting user.</param>
        /// <returns>A Task resolving the UserInfo instance.</returns>
        private async Task<UserInfo> UserInfoResolver(string username, IPEndPoint endpoint)
        {
            byte[] pictureBytes = null;

            if (!string.IsNullOrWhiteSpace(Options.Soulseek.Picture))
            {
                try
                {
                    // note: the Picture setting is validated at startup to ensure it exists and that
                    // it is readable
                    pictureBytes = await System.IO.File.ReadAllBytesAsync(Options.Soulseek.Picture);
                }
                catch (Exception ex)
                {
                    // this isn't a serious enough problem to prevent us from continuing, so we'll just
                    // log a warning and continue, omitting the picture
                    Log.Warning("Failed to read Soulseek picture {Picture}: {Message}", Options.Soulseek.Picture, ex.Message);
                }
            }

            if (Users.IsBlacklisted(username, endpoint.Address))
            {
                return new UserInfo(
                    description: Options.Soulseek.Description,
                    uploadSlots: 0,
                    queueLength: int.MaxValue,
                    hasFreeUploadSlot: false,
                    picture: pictureBytes);
            }

            try
            {
                // note: users must first be watched or cached for leech and privilege detection to work.
                // we are deliberately skipping it here; if the username is watched
                // leech detection works and they get accurate info, if not, they won't
                var groupName = await Users.GetOrFetchGroupAsync(username);

                // forecast the position at which this user would enter the queue if they were to request
                // a file at this moment. this will be zero if a slot is available and the transfer would
                // begin immediately
                var (group, totalSlots, freeSlots, forecastedPosition) = Transfers.Uploads.Queue.ForecastPosition(username);

                // if i get a user's info to determine whether i want to download files from them,
                // i want to know how many slots they have, which gives me an idea of how fast their
                // queue moves, and the length of the queue *ahead of me*, meaning how long i'd have to
                // wait until my first download starts.
                // revisited 3 years later: why was it important to leave this comment??
                var info = new UserInfo(
                    description: Options.Soulseek.Description,
                    uploadSlots: totalSlots,
                    queueLength: forecastedPosition,
                    hasFreeUploadSlot: freeSlots > 0,
                    picture: pictureBytes);

                return info;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to resolve user info: {Message}", ex.Message);
                throw;
            }
        }

        private async Task CleanupUserEnqueueSemaphoresAsync()
        {
            // don't wait if we can't get exclusive access immediately; we'll get it eventually
            if (await UserEnqueueSemaphoreSyncRoot.WaitAsync(0).ConfigureAwait(false))
            {
                try
                {
                    foreach (var kvp in UserEnqueueSemaphores)
                    {
                        // if we're able to obtain the semaphore immediately, there's nothing waiting on it
                        // and we're safe to dispose of it.  the sync root saves us from concurrency issues here
                        if (await kvp.Value.WaitAsync(0).ConfigureAwait(false))
                        {
                            UserEnqueueSemaphores.TryRemove(kvp.Key, out var removed);
                            removed.Dispose();
                            Log.Debug($"Cleaned up enqueue semaphore for user {kvp.Key}");
                        }
                    }
                }
                finally
                {
                    UserEnqueueSemaphoreSyncRoot.Release();
                }
            }
        }
    }
}