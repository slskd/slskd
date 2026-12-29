// <copyright file="Options.cs" company="JP Dillingham">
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
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.ComponentModel.DataAnnotations;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Text.Json.Serialization;
    using System.Text.RegularExpressions;
    using FluentFTP;
    using NetTools;
    using slskd.Authentication;
    using slskd.Configuration;
    using slskd.Events;
    using slskd.Relay;
    using slskd.Shares;
    using slskd.Transfers;
    using slskd.Validation;
    using Utility.CommandLine;
    using Utility.EnvironmentVariables;
    using YamlDotNet.Serialization;
    using SoulseekDiagnostics = Soulseek.Diagnostics;

    /// <summary>
    ///     Disambiguates options derived at startup from options that may update at run time.
    /// </summary>
    /// <remarks>
    ///     This class is added directly to dependency injection, but <see cref="Options"/> is not, so consumers must inject <see cref="OptionsAtStartup"/>
    ///     instead of <see cref="Options"/> to make it clear that these options will not change.  Options that may change should be accessed by injecting
    ///     <see cref="IOptionsMonitor{T}"/> or <see cref="IOptionsSnapshot{T}"/>, depending on the lifetime of the component.
    /// </remarks>
    public class OptionsAtStartup : Options
    {
    }

    /// <summary>
    ///     Application options.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         This class contains all application options, which may be sourced from (in order of precedence):
    ///         <list type="bullet">
    ///             <item>
    ///                 <term>Defaults</term>
    ///                 <description>Default values, statically defined in this class.</description>
    ///             </item>
    ///             <item>
    ///                 <term>Environment Variables</term>
    ///                 <description>Environment variables set at either the system or user scope.</description>
    ///             </item>
    ///             <item>
    ///                 <term>YAML Configuration File</term>
    ///                 <description>A YAML file containing a mapping of this class.</description>
    ///             </item>
    ///             <item>
    ///                 <term>Command Line</term>
    ///                 <description>Options provided via the command line when starting the application.</description>
    ///             </item>
    ///         </list>
    ///     </para>
    ///     <para>
    ///         Only the YAML configuration source can change at runtime and consumers of this class must be aware of this, either injecting
    ///         <see cref="IOptionsMonitor{T}"/> in components with a singleton lifetime, or <see cref="IOptionsSnapshot{T}"/> for transient or scoped lifetimes.
    ///     </para>
    ///     <para>
    ///         To obtain the Options specified at startup (discarding any updates that may have been applied since), inject <see cref="OptionsAtStartup"/>.
    ///     </para>
    ///     <para>
    ///         Options specified via the command line can not be overwritten by changes to the YAML file.  This is by design due to the immutable
    ///         nature of the command line string after the application is started.
    ///     </para>
    /// </remarks>
    public class Options : IValidatableObject
    {
        /// <summary>
        ///     Gets a value indicating whether to display the application version.
        /// </summary>
        [Argument('v', "version")]
        [Description("display version information")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public bool ShowVersion { get; init; } = false;

        /// <summary>
        ///     Gets a value indicating whether to display a list of command line arguments.
        /// </summary>
        [Argument('h', "help")]
        [Description("display command line usage")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public bool ShowHelp { get; init; } = false;

        /// <summary>
        ///     Gets a value indicating whether to display a list of configuration environment variables.
        /// </summary>
        [Argument(default, "envars")]
        [Description("display environment variables")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public bool ShowEnvironmentVariables { get; init; } = false;

        /// <summary>
        ///     Gets a value indicating whether to generate an X509 certificate and password.
        /// </summary>
        [Argument(default, "generate-cert")]
        [Description("generate X509 certificate and password for HTTPS")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public bool GenerateCertificate { get; init; } = false;

        /// <summary>
        ///     Gets a value indicating whether to generate a random secret.
        /// </summary>
        [Argument(default, "generate-secret")]
        [Description("generate random secret of the specified length")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public bool GenerateSecret { get; init; } = false;

        /// <summary>
        ///     Gets the location to which an OpenAPI spec should be written.
        /// </summary>
        [Argument(default, "generate-openapi")]
        [Description("generate an openapi spec and output to the specified file")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public string GenerateOpenAPI { get; init; }

        /// <summary>
        ///     Gets a value indicating whether the application should run in debug mode.
        /// </summary>
        [Argument('d', "debug")]
        [EnvironmentVariable("DEBUG")]
        [Description("run in debug mode")]
        [RequiresRestart]
        public bool Debug { get; init; } = Debugger.IsAttached;

        /// <summary>
        ///     Gets a value indicating whether the application should run in headless (no web UI) mode.
        /// </summary>
        [Argument('H', "headless")]
        [EnvironmentVariable("HEADLESS")]
        [Description("run in headless (no web UI) mode")]
        [RequiresRestart]
        public bool Headless { get; init; } = false;

        /// <summary>
        ///     Gets a value indicating whether remote configuration of options is allowed.
        /// </summary>
        [Argument(default, "remote-configuration")]
        [EnvironmentVariable("REMOTE_CONFIGURATION")]
        [Description("allow remote configuration")]
        public bool RemoteConfiguration { get; init; } = false;

        /// <summary>
        ///     Gets a value indicating whether remote file management is allowed.
        /// </summary>
        [Argument(default, "remote-file-management")]
        [EnvironmentVariable("REMOTE_FILE_MANAGEMENT")]
        [Description("allow remote file management")]
        public bool RemoteFileManagement { get; init; } = false;

        /// <summary>
        ///     Gets the unique name for this instance.
        /// </summary>
        [Argument('i', "instance-name")]
        [EnvironmentVariable("INSTANCE_NAME")]
        [Description("optional; a unique name for this instance")]
        [RequiresRestart]
        public string InstanceName { get; init; } = "default";

        /// <summary>
        ///     Gets optional flags.
        /// </summary>
        [Validate]
        public FlagsOptions Flags { get; init; } = new FlagsOptions();

        /// <summary>
        ///     Gets the path where application data is saved.
        /// </summary>
        [Argument('a', "app-dir")]
        [EnvironmentVariable("APP_DIR")]
        [Description("path where application data is saved")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public string AppDirectory { get; init; } = Program.DefaultAppDirectory;

        /// <summary>
        ///     Gets the path where application data is saved.
        /// </summary>
        [Argument('c', "config")]
        [EnvironmentVariable("CONFIG")]
        [Description("path to configuration file")]
        [Obsolete("Used only for documentation; see Program for actual implementation")]
        [JsonIgnore]
        [YamlIgnore]
        public string ConfigurationFile { get; init; } = Program.DefaultConfigurationFile;

        /// <summary>
        ///     Gets relay options.
        /// </summary>
        [Validate]
        public RelayOptions Relay { get; init; } = new RelayOptions();

        [Obsolete("temporary sentinel to warn users about breaking change.  use Transfers.Download.Destination.Permissions instead.")]
        public object Permissions { get; init; } = null;

        /// <summary>
        ///     Gets directory options.
        /// </summary>
        [Validate]
        [RequiresRestart]
        public DirectoriesOptions Directories { get; init; } = new DirectoriesOptions();

        /// <summary>
        ///     Gets share options.
        /// </summary>
        [Validate]
        public SharesOptions Shares { get; init; } = new SharesOptions();

        [Obsolete("temporary sentinel to warn users about breaking change.  use Transfers instead.")]
        public object Global { get; init; } = null;

        [Obsolete("temporary sentinel to warn users about breaking change.  use Transfers instead.")]
        public object Groups { get; init; } = null;

        /// <summary>
        ///     Gets transfer options.
        /// </summary>
        [Validate]
        public TransfersOptions Transfers { get; init; } = new TransfersOptions();

        /// <summary>
        ///     Gets blacklist options.
        /// </summary>
        [Validate]
        public BlacklistOptions Blacklist { get; init; } = new BlacklistOptions();

        /// <summary>
        ///     Gets filter options.
        /// </summary>
        [Validate]
        public FiltersOptions Filters { get; init; } = new FiltersOptions();

        /// <summary>
        ///     Gets a list of rooms to automatically join upon connection.
        /// </summary>
        [Argument(default, "rooms")]
        [EnvironmentVariable("ROOMS")]
        [Description("a list of rooms to automatically join")]
        public string[] Rooms { get; init; } = Array.Empty<string>();

        /// <summary>
        ///     Gets options for the web UI.
        /// </summary>
        [Validate]
        public WebOptions Web { get; init; } = new WebOptions();

        /// <summary>
        ///     Gets retention options.
        /// </summary>
        [Validate]
        public RetentionOptions Retention { get; init; } = new RetentionOptions();

        /// <summary>
        ///     Gets throttling options.
        /// </summary>
        [Validate]
        public ThrottlingOptions Throttling { get; init; } = new ThrottlingOptions();

        /// <summary>
        ///     Gets logger options.
        /// </summary>
        [Validate]
        [RequiresRestart]
        public LoggerOptions Logger { get; init; } = new LoggerOptions();

        /// <summary>
        ///     Gets metrics options.
        /// </summary>
        [Validate]
        [RequiresRestart]
        public MetricsOptions Metrics { get; init; } = new MetricsOptions();

        /// <summary>
        ///     Gets feature options.
        /// </summary>
        [Validate]
        [RequiresRestart]
        public FeatureOptions Feature { get; init; } = new FeatureOptions();

        /// <summary>
        ///     Gets options for the Soulseek client.
        /// </summary>
        [Validate]
        public SoulseekOptions Soulseek { get; init; } = new SoulseekOptions();

        [Obsolete("temporary sentinel to warn users about breaking change.  use Integrations instead.")]
        public object Integration { get; init; } = null;

        /// <summary>
        ///     Gets options for external integrations.
        /// </summary>
        [Validate]
        public IntegrationsOptions Integrations { get; init; } = new IntegrationsOptions();

        /// <summary>
        ///     Handles top-level validation that doesn't fit anywhere else.
        /// </summary>
        /// <param name="validationContext"></param>
        /// <returns></returns>
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var results = new List<ValidationResult>();

            if (InstanceName == Program.LocalHostName && Relay.Mode.ToEnum<RelayMode>() == RelayMode.Agent)
            {
                results.Add(new ValidationResult($"Instance name must be something other than '{Program.LocalHostName}' when operating in Relay Agent mode"));
            }

#pragma warning disable CS0618 // Type or member is obsolete
            if (Groups is not null || Global is not null)
            {
                results.Add(new ValidationResult("The 'global' and 'groups' keys have been moved under a new 'transfers' key.  See https://github.com/slskd/slskd/pull/1672 for details, and make the necessary changes to remove this error"));
            }

            if (Integration is not null)
            {
                results.Add(new ValidationResult("The 'integration' key has been renamed to 'integrations'.  Add an 's' to the end of the key to remove this error (no other changes were made)"));
            }

            if (Permissions is not null)
            {
                results.Add(new ValidationResult("The 'permissions' keys have been moved under a new 'destination' key under transfers -> download, and the behavior has changed.  See https://github.com/slskd/slskd/pull/1756 for details"));
            }
#pragma warning restore CS0618 // Type or member is obsolete

            return results;
        }

        /// <summary>
        ///     Optional flags.
        /// </summary>
        public class FlagsOptions
        {
            /// <summary>
            ///     Gets a value indicating whether the logo should be suppressed on startup.
            /// </summary>
            [Argument('n', "no-logo")]
            [EnvironmentVariable("NO_LOGO")]
            [Description("suppress logo on startup")]
            [RequiresRestart]
            public bool NoLogo { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether the application should quit after initialization.
            /// </summary>
            [Argument('x', "no-start")]
            [EnvironmentVariable("NO_START")]
            [Description("quit the application after initialization")]
            [RequiresRestart]
            public bool NoStart { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether the application should watch the configuration file for changes.
            /// </summary>
            [Argument(default, "no-config-watch")]
            [EnvironmentVariable("NO_CONFIG_WATCH")]
            [Description("do not watch the config file for changes")]
            [RequiresRestart]
            public bool NoConfigWatch { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether the application should connect to the Soulseek network on startup.
            /// </summary>
            [Argument(default, "no-connect")]
            [EnvironmentVariable("NO_CONNECT")]
            [Description("do not connect to the Soulseek network on startup")]
            [RequiresRestart]
            public bool NoConnect { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether the application should scan shared directories on startup.
            /// </summary>
            [Argument(default, "no-share-scan")]
            [EnvironmentVariable("NO_SHARE_SCAN")]
            [Description("do not scan shares on startup")]
            [RequiresRestart]
            public bool NoShareScan { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether shares should be forcibly re-scanned on startup.
            /// </summary>
            [Argument(default, "force-share-scan")]
            [EnvironmentVariable("FORCE_SHARE_SCAN")]
            [Description("force a share scan on startup")]
            [RequiresRestart]
            public bool ForceShareScan { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether to force database migrations to be applied on startup.
            /// </summary>
            [Argument(default, "force-migrations")]
            [EnvironmentVariable("FORCE_MIGRATIONS")]
            [Description("force database migrations to be applied on startup")]
            public bool ForceMigrations { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether the application should check for a newer version on startup.
            /// </summary>
            [Argument(default, "no-version-check")]
            [EnvironmentVariable("NO_VERSION_CHECK")]
            [Description("do not check for newer version at startup")]
            [RequiresRestart]
            public bool NoVersionCheck { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether Entity Framework queries should be logged.
            /// </summary>
            [Argument(default, "log-sql")]
            [EnvironmentVariable("LOG_SQL")]
            [Description("log SQL queries generated by Entity Framework")]
            [RequiresRestart]
            public bool LogSQL { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether to log unobserved Exceptions.
            /// </summary>
            [Argument(default, "log-unobserved-exceptions")]
            [EnvironmentVariable("LOG_UNOBSERVED_EXCEPTIONS")]
            [Description("log unobserved exceptions (caution: verbose)")]
            [RequiresRestart]
            public bool LogUnobservedExceptions { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether the application should run in experimental mode.
            /// </summary>
            [Argument(default, "experimental")]
            [EnvironmentVariable("EXPERIMENTAL")]
            [Description("run in experimental mode")]
            [RequiresRestart]
            public bool Experimental { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether the application should run in volatile mode.
            /// </summary>
            [Argument(default, "volatile")]
            [EnvironmentVariable("VOLATILE")]
            [Description("use volatile data storage (all data will be lost at shutdown)")]
            [RequiresRestart]
            public bool Volatile { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether user-defined regular expressions are case sensitive.
            /// </summary>
            [Argument(default, "case-sensitive-regex")]
            [EnvironmentVariable("CASE_SENSITIVE_REGEX")]
            [Description("user-defined regular expressions are case sensitive")]
            [RequiresRestart]
            public bool CaseSensitiveRegEx { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether to use legacy TCP keepalive options, for Windows
            ///     versions prior to Windows 10, version 1709 (and associated Server SKUs).
            /// </summary>
            [Argument(default, "legacy-windows-tcp-keepalive")]
            [EnvironmentVariable("LEGACY_WINDOWS_TCP_KEEPALIVE")]
            [Description("use a legacy TCP keepalive strategy for older Windows versions")]
            public bool LegacyWindowsTcpKeepalive { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether to use the uploaded shares from Relay agents as the source of
            ///     truth for file existence and size, instead of querying the agent prior to enqueueing the file.
            /// </summary>
            [Argument(default, "optimistic-relay-file-info")]
            [EnvironmentVariable("OPTIMISTIC_RELAY_FILE_INFO")]
            [Description("use uploaded relay shares as source of truth for file existence and size")]
            public bool OptimisticRelayFileInfo { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether SQLite pooling should be disabled.
            /// </summary>
            [Argument(default, "no-sqlite-pooling")]
            [EnvironmentVariable("NO_SQLITE_POOLING")]
            [Description("disable SQLite pooling")]
            public bool NoSqlitePooling { get; init; } = false;
        }

        /// <summary>
        ///     Relay options.
        /// </summary>
        public class RelayOptions : IValidatableObject
        {
            /// <summary>
            ///     Gets a value indicating whether the relay is enabled.
            /// </summary>
            [Argument('r', "relay")]
            [EnvironmentVariable("RELAY")]
            [Description("enable relay")]
            [RequiresRestart]
            public bool Enabled { get; init; } = false;

            /// <summary>
            ///     Gets the relay mode.
            /// </summary>
            [Argument('m', "relay-mode")]
            [EnvironmentVariable("RELAY_MODE")]
            [Description("relay mode; controller, agent")]
            [RequiresRestart]
            [Enum(typeof(RelayMode))]
            public string Mode { get; init; } = RelayMode.Controller.ToString().ToLowerInvariant();

            /// <summary>
            ///     Gets the controller configuration.
            /// </summary>
            public RelayControllerConfigurationOptions Controller { get; init; } = new RelayControllerConfigurationOptions();

            /// <summary>
            ///     Gets the agent configuration.
            /// </summary>
            public Dictionary<string, RelayAgentConfigurationOptions> Agents { get; init; } = new();

            public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
            {
                var mode = Mode.ToEnum<RelayMode>();
                var results = new List<ValidationResult>();
                var modeResults = new List<ValidationResult>();

                if (mode == RelayMode.Agent && !Validator.TryValidateObject(Controller, new ValidationContext(Controller), modeResults, validateAllProperties: true))
                {
                    results.Add(new CompositeValidationResult("Controller", modeResults));
                }
                else
                {
                    // determine whether any InstanceName is used more than once
                    var instanceNames = Agents.Values.Select(a => a.InstanceName);

                    if (instanceNames.Count() != instanceNames.Distinct().Count())
                    {
                        modeResults.Add(new ValidationResult("One or more Agent instance names are duplicated.  Ensure instance names are unique."));
                    }

                    foreach (var (name, agent) in Agents)
                    {
                        var res = new List<ValidationResult>();
                        if (!Validator.TryValidateObject(agent, new ValidationContext(agent), res, validateAllProperties: true))
                        {
                            modeResults.Add(new CompositeValidationResult(name, res));
                        }
                    }

                    if (modeResults.Any())
                    {
                        results.Add(new CompositeValidationResult("Agents", modeResults));
                    }
                }

                return results;
            }

            /// <summary>
            ///     Relay controller configuration options.
            /// </summary>
            public class RelayControllerConfigurationOptions
            {
                /// <summary>
                ///     Gets the controller address.
                /// </summary>
                [Argument(default, "controller-address")]
                [EnvironmentVariable("CONTROLLER_ADDRESS")]
                [Description("controller address url")]
                [Url]
                [NotNullOrWhiteSpace]
                public string Address { get; init; }

                /// <summary>
                ///     Gets a value indicating whether controller certificate errors should be ignored.
                /// </summary>
                [Argument(default, "controller-ignore-certificate-errors")]
                [EnvironmentVariable("CONTROLLER_IGNORE_CERTIFICATE_ERRORS")]
                [Description("ignore controller certificate errors")]
                public bool IgnoreCertificateErrors { get; init; } = false;

                /// <summary>
                ///     Gets the controller API key.
                /// </summary>
                [Argument(default, "controller-api-key")]
                [EnvironmentVariable("CONTROLLER_API_KEY")]
                [Description("controller api key")]
                [StringLength(255, MinimumLength = 16)]
                [NotNullOrWhiteSpace]
                [Secret]
                public string ApiKey { get; init; }

                /// <summary>
                ///     Gets the controller secret.
                /// </summary>
                [Argument(default, "controller-secret")]
                [EnvironmentVariable("CONTROLLER_SECRET")]
                [Description("shared secret")]
                [StringLength(255, MinimumLength = 16)]
                [NotNullOrWhiteSpace]
                [Secret]
                public string Secret { get; init; }

                /// <summary>
                ///     Gets a value indicating whether to receive completed downloads from the controller.
                /// </summary>
                [Argument(default, "controller-downloads")]
                [EnvironmentVariable("CONTROLLER_DOWNLOADS")]
                [Description("receive completed downloads from the controller")]
                public bool Downloads { get; init; } = false;
            }

            /// <summary>
            ///     Relay agent configuration options.
            /// </summary>
            public class RelayAgentConfigurationOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets the agent instance name.
                /// </summary>
                [Description("the name for this agent")]
                [StringLength(255, MinimumLength = 1)]
                [NotNullOrWhiteSpace]
                [Secret]
                public string InstanceName { get; init; }

                /// <summary>
                ///     Gets the agent secret.
                /// </summary>
                [Description("shared secret for this agent")]
                [StringLength(255, MinimumLength = 16)]
                [NotNullOrWhiteSpace]
                [Secret]
                public string Secret { get; init; }

                /// <summary>
                ///     Gets the comma separated list of CIDRs that are authorized to connect as this agent.
                /// </summary>
                [Description("optional; comma separated list of CIDRs that are authorized to connect as this agent")]
                public string Cidr { get; init; } = "0.0.0.0/0,::/0";

                /// <summary>
                ///     Extended validation.
                /// </summary>
                /// <param name="validationContext"></param>
                /// <returns></returns>
                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    var results = new List<ValidationResult>();

                    foreach (var cidr in Cidr.Split(','))
                    {
                        try
                        {
                            if (cidr.StartsWith("::ffff", StringComparison.OrdinalIgnoreCase))
                            {
                                throw new Exception("IPv4 mapped IPv6 addresses are not allowed");
                            }

                            _ = IPAddressRange.Parse(cidr);
                        }
                        catch (Exception ex)
                        {
                            results.Add(new ValidationResult($"CIDR {cidr} is invalid: {ex.Message}"));
                        }
                    }

                    return results;
                }
            }
        }

        /// <summary>
        ///     Directory options.
        /// </summary>
        public class DirectoriesOptions
        {
            /// <summary>
            ///     Gets the path where incomplete downloads are saved.
            /// </summary>
            [Argument(default, "incomplete")]
            [EnvironmentVariable("INCOMPLETE_DIR")]
            [Description("path where incomplete downloads are saved")]
            [AbsolutePath(OperatingSystem.Current)]
            [NonTraversingPath]
            [DirectoryExists(ensureWriteable: true)]
            [RequiresRestart]
            public string Incomplete { get; init; } = Program.DefaultIncompleteDirectory;

            /// <summary>
            ///     Gets the path where downloaded files are saved.
            /// </summary>
            [Argument('o', "downloads")]
            [EnvironmentVariable("DOWNLOADS_DIR")]
            [Description("path where downloaded files are saved")]
            [AbsolutePath(OperatingSystem.Current)]
            [NonTraversingPath]
            [DirectoryExists(ensureWriteable: true)]
            [RequiresRestart]
            public string Downloads { get; init; } = Program.DefaultDownloadsDirectory;
        }

        /// <summary>
        ///     Share options.
        /// </summary>
        public class SharesOptions : IValidatableObject
        {
            /// <summary>
            ///     Gets the list of paths to shared files.
            /// </summary>
            [Argument('s', "shared")]
            [EnvironmentVariable("SHARED_DIR")]
            [Description("paths to shared files")]
            public string[] Directories { get; init; } = Array.Empty<string>();

            /// <summary>
            ///     Gets the list of shared file filters.
            /// </summary>
            [Argument(default, "share-filter")]
            [EnvironmentVariable("SHARE_FILTER")]
            [Description("regular expressions to filter files from shares")]
            public string[] Filters { get; init; } = Array.Empty<string>();

            /// <summary>
            ///     Share caching options.
            /// </summary>
            [Validate]
            public ShareCacheOptions Cache { get; init; } = new ShareCacheOptions();

            /// <summary>
            ///     Extended validation.
            /// </summary>
            /// <param name="validationContext"></param>
            /// <returns></returns>
            public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
            {
                var results = new List<ValidationResult>();

                results.AddRange(ValidateShares());
                results.AddRange(ValidateFilters());

                return results;
            }

            private IEnumerable<ValidationResult> ValidateShares()
            {
                var results = new List<ValidationResult>();

                var directories = Directories ?? Enumerable.Empty<string>();

                bool IsBlankPath(string share) => Regex.IsMatch(FileSafety.LocalizePath(share), @"^(!|-){0,1}(\[[^\]]*\])$");
                directories?.Where(share => IsBlankPath(share)).ToList()
                    .ForEach(blank => results.Add(new ValidationResult($"Share {blank} does not specify a path")));

                bool IsRootMount(string share) => Regex.IsMatch(FileSafety.LocalizePath(share), @"^(!|-){0,1}(\[[^\]]*\])/$");
                directories?.Where(share => IsRootMount(share)).ToList()
                    .ForEach(blank => results.Add(new ValidationResult($"Share {blank} specifies a root mount, which is not supported.")));

                // starts with '/', 'X:', or '\\'
                bool IsAbsolutePath(string share) => Regex.IsMatch(FileSafety.LocalizePath(share), @"^(!|-){0,1}(\[[^\]]*\])?(\/|[a-zA-Z]:|\\\\).*$");
                directories?.Where(share => !IsAbsolutePath(share)).ToList()
                    .ForEach(relativePath => results.Add(new ValidationResult($"Share {relativePath} contains a relative path; only absolute paths are supported.")));

                // contains /./ or /../ or \.\ or \..\ or ..\ or ../ or \.. or /..
                // which is resolved by some OS and will cause weird, unintended side effects
                bool ContainsTraversalSegments(string share) => Regex.IsMatch(FileSafety.LocalizePath(share), @"^\.+[\/\\]?|[\/\\]\.+[\/\\]|[\/\\]\.+$");
                directories?.Where(share => ContainsTraversalSegments(share)).ToList()
                    .ForEach(badPath => results.Add(new ValidationResult($"Share {badPath} contains an unsafe path traversal segment.")));

                (string Raw, string Alias, string Path) Digest(string share)
                {
                    var matches = Regex.Matches(share, @"^(!|-){0,1}\[([^\]]*)\](.*)$");

                    if (matches.Any())
                    {
                        return (share, matches[0].Groups[2].Value, matches[0].Groups[3].Value);
                    }

#pragma warning disable S3878 // Arrays should not be created for params parameters
                    return (share, share.Split(new[] { '/', '\\' }).Last(), share);
#pragma warning restore S3878 // Arrays should not be created for params parameters
                }

                var digestedShared = directories
                    .Select(share => Digest(share.TrimEnd('/', '\\')))
                    .ToHashSet();

                // make sure all aliases are distinct
                digestedShared.GroupBy(share => share.Alias).Where(group => group.Count() > 1).ToList()
                    .ForEach(overlap => results.Add(new ValidationResult($"Shares {string.Join(", ", overlap.Select(s => $"'{s.Raw}'"))} collide. Specify an alias for one or both to disambiguate them.")));

                // make sure the same path hasn't been specified twice, under different aliases
                digestedShared.GroupBy(share => share.Path).Where(group => group.Count() > 1).ToList()
                    .ForEach(dupe => results.Add(new ValidationResult($"Shares {string.Join(", ", dupe.Select(s => $"'{s.Raw}'"))} alias the same path")));

                // make sure each share has an alias, or is alias-able, and that the alias is valid
                foreach (var share in digestedShared)
                {
                    if (string.IsNullOrWhiteSpace(share.Alias))
                    {
                        results.Add(new ValidationResult($"Share '{share.Raw}' is invalid; alias may not be null, empty or consist of only whitespace"));
                    }
                    else if (share.Alias.Contains('\\') || share.Alias.Contains('/'))
                    {
                        results.Add(new ValidationResult($"Share '{share.Raw}' is invalid; aliases may not contain path separators '/' or '\\'"));
                    }
                }

                return results;
            }

            private IEnumerable<ValidationResult> ValidateFilters()
            {
                var results = new List<ValidationResult>();

                foreach (var filter in Filters)
                {
                    if (!filter.IsValidRegex())
                    {
                        results.Add(new ValidationResult($"Share filter '{filter}' is not a valid regular expression"));
                    }
                }

                return results;
            }

            /// <summary>
            ///     Share caching options.
            /// </summary>
            public class ShareCacheOptions
            {
                /// <summary>
                ///     Gets the type of storage to use for the share cache.
                /// </summary>
                [Argument(default, "share-cache-storage-mode")]
                [EnvironmentVariable("SHARE_CACHE_STORAGE_MODE")]
                [Description("the type of storage to use for the cache")]
                [Enum(typeof(StorageMode))]
                [RequiresRestart]
                public string StorageMode { get; init; } = slskd.Shares.StorageMode.Memory.ToString().ToLowerInvariant();

                /// <summary>
                ///     Gets the number of workers to use while scanning shares.
                /// </summary>
                [Argument(default, "share-cache-workers")]
                [EnvironmentVariable("SHARE_CACHE_WORKERS")]
                [Description("the number of workers to use while scanning shares")]
                [Range(1, 128)]
                [RequiresRestart]
                public int Workers { get; init; } = Environment.ProcessorCount;

                /// <summary>
                ///     Gets the time to retain the cache (the interval on which to re-scan automatically), in minutes.
                /// </summary>
                [Argument(default, "share-cache-retention")]
                [EnvironmentVariable("SHARE_CACHE_RETENTION")]
                [Description("the time to retain the cache (re-scan interval), in minutes")]
                [Range(60, int.MaxValue)]
                public int? Retention { get; init; } = null;
            }
        }

        /// <summary>
        ///     Transfer options.
        /// </summary>
        public class TransfersOptions
        {
            /// <summary>
            ///     Gets global upload options.
            /// </summary>
            [Validate]
            public GlobalUploadOptions Upload { get; init; } = new GlobalUploadOptions();

            /// <summary>
            ///     Gets global download options.
            /// </summary>
            [Validate]
            public GlobalDownloadOptions Download { get; init; } = new GlobalDownloadOptions();

            /// <summary>
            ///     Gets user groups.
            /// </summary>
            [Validate]
            public GroupsOptions Groups { get; init; } = new GroupsOptions();

            /// <summary>
            ///     Global upload options.
            /// </summary>
            public class GlobalUploadOptions
            {
                /// <summary>
                ///     Gets the limit for the total number of upload slots.
                /// </summary>
                [Argument(default, "upload-slots")]
                [EnvironmentVariable("UPLOAD_SLOTS")]
                [Description("the total number of upload slots")]
                [RequiresRestart]
                [Range(1, int.MaxValue)]
                public int Slots { get; init; } = 10;

                /// <summary>
                ///     Gets the total upload speed limit, in kibibytes.
                /// </summary>
                [Argument(default, "upload-speed-limit")]
                [EnvironmentVariable("UPLOAD_SPEED_LIMIT")]
                [Description("the total upload speed limit")]
                [Range(1, int.MaxValue)]
                public int SpeedLimit { get; init; } = int.MaxValue;

                /// <summary>
                ///     Gets global limits.
                /// </summary>
                [Validate]
                public LimitsOptions Limits { get; init; } = new LimitsOptions();
            }

            /// <summary>
            ///     Gets global download options.
            /// </summary>
            public class GlobalDownloadOptions
            {
                /// <summary>
                ///     Gets the limit for the total number of download slots.
                /// </summary>
                [Argument(default, "download-slots")]
                [EnvironmentVariable("DOWNLOAD_SLOTS")]
                [Description("the total number of download slots")]
                [RequiresRestart]
                [Range(1, int.MaxValue)]
                public int Slots { get; init; } = int.MaxValue;

                /// <summary>
                ///     Gets the total download speed limit, in kibibytes.
                /// </summary>
                [Argument(default, "download-speed-limit")]
                [EnvironmentVariable("DOWNLOAD_SPEED_LIMIT")]
                [Description("the total download speed limit")]
                [Range(1, int.MaxValue)]
                public int SpeedLimit { get; init; } = int.MaxValue;

                /// <summary>
                ///     Gets download retry options.
                /// </summary>
                [Validate]
                public RetryOptions Retry { get; init; } = new RetryOptions();

                /// <summary>
                ///     Gets download destination options.
                /// </summary>
                [Validate]
                public DestinationOptions Destination { get; init; } = new DestinationOptions();

                /// <summary>
                ///     Download retry options.
                /// </summary>
                public class RetryOptions
                {
                    /// <summary>
                    ///     Gets the maximum number of times to retry a failed transfer.
                    /// </summary>
                    [Range(1, int.MaxValue)]
                    public int Attempts { get; init; } = 3;

                    /// <summary>
                    ///     Gets the base time to wait between retry attempts, in milliseconds.
                    /// </summary>
                    [Range(1000, int.MaxValue)]
                    public int Delay { get; init; } = 5000;

                    /// <summary>
                    ///     Gets the maximum time to wait between retry attempts, in milliseconds.
                    /// </summary>
                    [Range(30_000, int.MaxValue)]
                    public int MaxDelay { get; init; } = 60_000;

                    /// <summary>
                    ///     Gets the strategy for handling partial files upon retry.
                    /// </summary>
                    [Enum(typeof(RetryPartialStrategy))]
                    public string Partial { get; init; } = RetryPartialStrategy.Resume.ToString().ToLowerInvariant();
                }

                /// <summary>
                ///     Download destination options.
                /// </summary>
                public class DestinationOptions
                {
                    /// <summary>
                    ///     Gets the destination subdirectory for the files in the batch.
                    /// </summary>
                    [RelativePath(OperatingSystem.All)]
                    [NonTraversingPath]
                    [String(AllowNull = true, AllowEmpty = false, AllowWhiteSpace = false, MinimumLength = 1)]
                    public string Subdirectory { get; init; } = "${SOURCE_DIRECTORY}";

                    /// <summary>
                    ///     Gets the strategy for handling existing files on disk.
                    /// </summary>
                    [Enum(typeof(DestinationExistsStrategy))]
                    public string Exists { get; init; } = DestinationExistsStrategy.Rename.ToString().ToLowerInvariant();

                    /// <summary>
                    ///     Gets the permissions to apply to downloaded files and directories.
                    /// </summary>
                    [Validate]
                    public DestinationPermissionsOptions Permissions { get; init; } = new DestinationPermissionsOptions();

                    /// <summary>
                    ///     Download destination permission options.
                    /// </summary>
                    public class DestinationPermissionsOptions : IValidatableObject
                    {
                        /// <summary>
                        ///     Gets the permissions to apply to newly created files.
                        /// </summary>
                        /// <remarks>
                        ///     Applicable to non-Windows operating systems, only.
                        /// </remarks>
                        public string Mode { get; init; }

                        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                        {
                            var results = new List<ValidationResult>();

                            if (!string.IsNullOrEmpty(Mode))
                            {
                                var regEx = new Regex("^[0-7]{3,4}$", RegexOptions.Compiled);

                                if (!regEx.IsMatch(Mode))
                                {
                                    results.Add(new ValidationResult($"Field {nameof(Mode)} is invalid. Specify a three- or four-character string consisting of only 0-7 (chmod syntax, [0]000-[7]777, inclusive)"));
                                }
                            }

                            return results;
                        }
                    }
                }
            }

            /// <summary>
            ///     User groups.
            /// </summary>
            public class GroupsOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets options for the default user group.
                /// </summary>
                /// <remarks>
                ///     These options apply to users that are not privileged, have not been identified as leechers,
                ///     and have not been added as a member of any group.
                /// </remarks>
                [Validate]
                public BaseGroupOptions Default { get; init; } = new BaseGroupOptions();

                /// <summary>
                ///     Gets options for the leecher user group.
                /// </summary>
                /// <remarks>
                ///     These options apply to users that have been identified as leechers, and have not been added as a member of any group.
                /// </remarks>
                [Validate]
                public LeecherOptions Leechers { get; init; } = new LeecherOptions();

                /// <summary>
                ///     Gets options for the blacklisted user group.
                /// </summary>
                [Validate]
                public BlacklistedOptions Blacklisted { get; init; } = new BlacklistedOptions();

                /// <summary>
                ///     Gets user defined groups and options.
                /// </summary>
                [Validate]
                public Dictionary<string, UserDefinedOptions> UserDefined { get; init; } = new Dictionary<string, UserDefinedOptions>();

                /// <summary>
                ///     Extended validation.
                /// </summary>
                /// <param name="validationContext"></param>
                /// <returns></returns>
                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    var builtInGroups = new[] { Application.PrivilegedGroup, Application.DefaultGroup, Application.LeecherGroup };
                    var intersection = UserDefined.Keys.Intersect(builtInGroups);

                    return intersection.Select(group => new ValidationResult($"User defined group '{group}' collides with a built in group.  Choose a different name."));
                }

                /// <summary>
                ///     Options that are common to all groups.
                /// </summary>
                public class BaseGroupOptions
                {
                    /// <summary>
                    ///     Gets upload options.
                    /// </summary>
                    [Validate]
                    public GroupUploadOptions Upload { get; init; } = new GroupUploadOptions();

                    /// <summary>
                    ///     User group upload options.
                    /// </summary>
                    public class GroupUploadOptions
                    {
                        /// <summary>
                        ///     Gets the priority of the group.
                        /// </summary>
                        [Range(1, int.MaxValue)]
                        public int Priority { get; init; } = 1;

                        /// <summary>
                        ///     Gets the queue strategy for the group.
                        /// </summary>
                        [Enum(typeof(Transfers.QueueStrategy))]
                        public string Strategy { get; init; } = slskd.Transfers.QueueStrategy.RoundRobin.ToString().ToLowerInvariant();

                        /// <summary>
                        ///     Gets the limit for the total number of upload slots for the group.
                        /// </summary>
                        [Range(1, int.MaxValue)]
                        public int Slots { get; init; } = int.MaxValue;

                        /// <summary>
                        ///     Gets the total upload speed limit for the group, in kibibytes.
                        /// </summary>
                        [Range(1, int.MaxValue)]
                        public int SpeedLimit { get; init; } = int.MaxValue;

                        /// <summary>
                        ///     Gets limit options.
                        /// </summary>
                        [Validate]
                        public LimitsOptions Limits { get; init; } = new LimitsOptions();
                    }
                }

                /// <summary>
                ///     Built in leecher group options.
                /// </summary>
                public class LeecherOptions : BaseGroupOptions
                {
                    /// <summary>
                    ///     Gets leecher threshold options.
                    /// </summary>
                    [Validate]
                    public ThresholdOptions Thresholds { get; init; } = new ThresholdOptions();

                    /// <summary>
                    ///     Leecher threshold options.
                    /// </summary>
                    public class ThresholdOptions
                    {
                        /// <summary>
                        ///     Gets the minimum number of shared files required to avoid being classified as a leecher.
                        /// </summary>
                        [Range(1, int.MaxValue)]
                        public int Files { get; init; } = 1;

                        /// <summary>
                        ///     Gets the minimum number of shared directories required to avoid being classified as a leecher.
                        /// </summary>
                        [Range(1, int.MaxValue)]
                        public int Directories { get; init; } = 1;
                    }
                }

                /// <summary>
                ///     Built in blacklisted group options.
                /// </summary>
                public class BlacklistedOptions : IValidatableObject
                {
                    /// <summary>
                    ///     Gets the list of group member usernames.
                    /// </summary>
                    public string[] Members { get; init; } = Array.Empty<string>();

                    /// <summary>
                    ///     Gets the list of regular expression patterns matched against usernames.
                    /// </summary>
                    public string[] Patterns { get; init; } = Array.Empty<string>();

                    /// <summary>
                    ///     Gets the list of group CIDRs.
                    /// </summary>
                    public string[] Cidrs { get; init; } = Array.Empty<string>();

                    /// <summary>
                    ///     Extended validation.
                    /// </summary>
                    /// <param name="validationContext"></param>
                    /// <returns></returns>
                    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                    {
                        var results = new List<ValidationResult>();

                        foreach (var pattern in Patterns ?? Array.Empty<string>())
                        {
                            if (!pattern.IsValidRegex())
                            {
                                results.Add(new ValidationResult($"Pattern '{pattern}' is not a valid regular expression"));
                            }
                        }

                        foreach (var cidr in Cidrs ?? Array.Empty<string>())
                        {
                            try
                            {
                                if (cidr.StartsWith("::ffff", StringComparison.OrdinalIgnoreCase))
                                {
                                    throw new Exception("IPv4 mapped IPv6 addresses are not allowed");
                                }

                                _ = IPAddressRange.Parse(cidr);
                            }
                            catch (Exception ex)
                            {
                                results.Add(new ValidationResult($"CIDR {cidr} is invalid: {ex.Message}"));
                            }
                        }

                        return results;
                    }
                }

                /// <summary>
                ///     User defined user group options.
                /// </summary>
                public class UserDefinedOptions : BaseGroupOptions
                {
                    /// <summary>
                    ///     Gets the list of group member usernames.
                    /// </summary>
                    public string[] Members { get; init; } = Array.Empty<string>();
                }
            }

            /// <summary>
            ///     Limit options.
            /// </summary>
            public class LimitsOptions
            {
                /// <summary>
                ///     Gets limits for queued transfers.
                /// </summary>
                [Validate]
                public Limits Queued { get; init; } = new Limits();

                /// <summary>
                ///     Gets daily limits for transfers.
                /// </summary>
                [Validate]
                public Limits Daily { get; init; } = new Limits();

                /// <summary>
                ///     Gets weekly limits for transfers.
                /// </summary>
                [Validate]
                public Limits Weekly { get; init; } = new Limits();

                /// <summary>
                ///     Limits.
                /// </summary>
                public class Limits
                {
                    /// <summary>
                    ///     Gets the limit for number of files.
                    /// </summary>
                    [Range(1, int.MaxValue)]
                    public int? Files { get; init; } = null;

                    /// <summary>
                    ///     Gets the limit for number of megabytes.
                    /// </summary>
                    [Range(1, int.MaxValue)]
                    public int? Megabytes { get; init; } = null;

                    /// <summary>
                    ///     Gets the limit for number of failures.
                    /// </summary>
                    [Range(1, int.MaxValue)]
                    public int? Failures { get; init; } = null;
                }
            }
        }

        /// <summary>
        ///     Feature options.
        /// </summary>
        public class FeatureOptions
        {
            /// <summary>
            ///     Gets a value indicating whether OpenAPI documentation and UI should be enabled.
            /// </summary>
            [Argument(default, "openapi")]
            [EnvironmentVariable("OPENAPI")]
            [Description("enable OpenAPI documentation and UI")]
            [RequiresRestart]
            public bool OpenApi { get; init; } = false;
        }

        /// <summary>
        ///     Blacklist options.
        /// </summary>
        public class BlacklistOptions : IValidatableObject
        {
            /// <summary>
            ///     Gets a value indicating whether blacklist file support should be enabled.
            /// </summary>
            [Argument(default, "enable-blacklist")]
            [EnvironmentVariable("BLACKLIST")]
            [Description("enable blacklist file support")]
            [RequiresRestart]
            public bool Enabled { get; init; }

            /// <summary>
            ///     Gets the path to the blacklist file.
            /// </summary>
            [Argument(default, "blacklist-file")]
            [EnvironmentVariable("BLACKLIST_FILE")]
            [Description("path to blacklist file")]
            [FileExists(FileAccess.Read)]
            public string File { get; init; }

            /// <summary>
            ///     Extended validation.
            /// </summary>
            /// <param name="validationContext"></param>
            /// <returns></returns>
            public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
            {
                var results = new List<ValidationResult>();

                if (!Enabled)
                {
                    return results;
                }

                if (string.IsNullOrWhiteSpace(File))
                {
                    results.Add(new ValidationResult("The Enabled field is true, but no File has been specified."));
                    return results;
                }

                // loading/validating the entire list will be costly on low spec systems
                // just make sure that we can detect a valid format and leave it at that
                // if there's a problem with any of the entries, the load will fail and
                // kill the application
                try
                {
                    // async not supported here, .Result is all we have
                    _ = slskd.Blacklist.DetectFormat(File).Result;
                }
                catch
                {
                    results.Add(new ValidationResult("Failed to detect blacklist format. Only CIDR, P2P and DAT formats are supported"));
                }

                return results;
            }
        }

        /// <summary>
        ///     Filter options.
        /// </summary>
        public class FiltersOptions
        {
            /// <summary>
            ///     Gets search filter options.
            /// </summary>
            [Validate]
            public SearchOptions Search { get; init; } = new SearchOptions();

            /// <summary>
            ///     Search filter options.
            /// </summary>
            public class SearchOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets the list of search request filters.
                /// </summary>
                [Argument(default, "search-request-filter")]
                [EnvironmentVariable("SEARCH_REQUEST_FILTER")]
                [Description("regular expressions to filter incoming search requests")]
                public string[] Request { get; init; } = Array.Empty<string>();

                /// <summary>
                ///     Extended validation.
                /// </summary>
                /// <param name="validationContext"></param>
                /// <returns></returns>
                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    var results = new List<ValidationResult>();

                    foreach (var filter in Request)
                    {
                        if (!filter.IsValidRegex())
                        {
                            results.Add(new ValidationResult($"Search request filter '{filter}' is not a valid regular expression"));
                        }
                    }

                    return results;
                }
            }
        }

        /// <summary>
        ///     Logger options.
        /// </summary>
        public class LoggerOptions
        {
            /// <summary>
            ///     Gets the URL to a Grafana Loki instance to which to log.
            /// </summary>
            [Argument(default, "loki")]
            [EnvironmentVariable("LOKI")]
            [Description("optional; url to a Grafana Loki instance to which to log")]
            [RequiresRestart]
            [Secret]
            public string Loki { get; init; } = null;

            /// <summary>
            ///     Gets a value indicating whether to write logs to disk.
            /// </summary>
            [Argument(default, "no-disk-logger")]
            [EnvironmentVariable("NO_DISK_LOGGER")]
            [Description("disable logging to disk")]
            [RequiresRestart]
            public bool NoDisk { get; init; } = false;

            /// <summary>
            ///     Gets a value indicating whether to suppress colorization of console logs.
            /// </summary>
            [Argument(default, "no-color")]
            [EnvironmentVariable("NO_COLOR")]
            [Description("disable console log colors")]
            [RequiresRestart]
            public bool NoColor { get; init; } = false;
        }

        /// <summary>
        ///     Retention options.
        /// </summary>
        public class RetentionOptions
        {
            /// <summary>
            ///     Gets the time to retain searches, in minutes.
            /// </summary>
            [Range(5, maximum: int.MaxValue)]
            public int? Search { get; init; } = null;

            /// <summary>
            ///     Gets transfer retention options.
            /// </summary>
            [Validate]
            public TransferRetentionOptions Transfers { get; init; } = new TransferRetentionOptions();

            /// <summary>
            ///     Gets file retention options.
            /// </summary>
            [Validate]
            public FileRetentionOptions Files { get; init; } = new FileRetentionOptions();

            /// <summary>
            ///     Gets the time to retain logs, in days.
            /// </summary>
            [Range(2, maximum: int.MaxValue)]
            public int Logs { get; init; } = 14;

            /// <summary>
            ///     Transfer retention options.
            /// </summary>
            public class TransferRetentionOptions
            {
                /// <summary>
                ///     Gets upload retention options.
                /// </summary>
                [Validate]
                public TransferTypeRetentionOptions Upload { get; init; } = new TransferTypeRetentionOptions();

                /// <summary>
                ///     Gets download retention options.
                /// </summary>
                [Validate]
                public TransferTypeRetentionOptions Download { get; init; } = new TransferTypeRetentionOptions();

                /// <summary>
                ///     Transfer retention options.
                /// </summary>
                public class TransferTypeRetentionOptions
                {
                    /// <summary>
                    ///     Gets the time to retain successful transfers, in minutes.
                    /// </summary>
                    [Range(5, maximum: int.MaxValue)]
                    public int? Succeeded { get; init; } = null;

                    /// <summary>
                    ///     Gets the time to retain errored transfers, in minutes.
                    /// </summary>
                    [Range(5, maximum: int.MaxValue)]
                    public int? Errored { get; init; } = null;

                    /// <summary>
                    ///     Gets the time to retain cancelled transfers, in minutes.
                    /// </summary>
                    [Range(5, maximum: int.MaxValue)]
                    public int? Cancelled { get; init; } = null;

                    /// <summary>
                    ///     Gets the time to retain unsuccessful (including errored and cancelled) transfers, in minutes.
                    /// </summary>
                    [Range(5, maximum: int.MaxValue)]
                    public int? Failed { get; init; } = null;
                }
            }

            /// <summary>
            ///     File retention options.
            /// </summary>
            public class FileRetentionOptions
            {
                /// <summary>
                ///     Gets the time to retain completed files, in minutes.
                /// </summary>
                [Range(30, maximum: int.MaxValue)]
                public int? Complete { get; init; } = null;

                /// <summary>
                ///     Gets the time to retain incomplete files, in minutes.
                /// </summary>
                [Range(30, maximum: int.MaxValue)]
                public int? Incomplete { get; init; } = null;
            }
        }

        /// <summary>
        ///     Throttling options.
        /// </summary>
        public class ThrottlingOptions
        {
            /// <summary>
            ///     Gets search throttling options.
            /// </summary>
            [Validate]
            public SearchThrottlingOptions Search { get; init; } = new SearchThrottlingOptions();

            /// <summary>
            ///     Search throttling options.
            /// </summary>
            public class SearchThrottlingOptions
            {
                /// <summary>
                ///     Gets incoming search throttling options.
                /// </summary>
                [Validate]
                public IncomingSearchThrottlingOptions Incoming { get; init; } = new IncomingSearchThrottlingOptions();

                /// <summary>
                ///     Search response throttling options.
                /// </summary>
                public class IncomingSearchThrottlingOptions
                {
                    /// <summary>
                    ///     Gets the limit for the number of concurrent search response operations.
                    /// </summary>
                    [Argument(default, "throttling-search-incoming-concurrency")]
                    [EnvironmentVariable("THROTTLING_SEARCH_INCOMING_CONCURRENCY")]
                    [Range(1, 100)]
                    [RequiresRestart]
                    public int Concurrency { get; init; } = 10;

                    /// <summary>
                    ///     Gets the limit for the number of queued search response operations, after which requests will be discarded.
                    /// </summary>
                    [Argument(default, "throttling-search-incoming-circuit-breaker")]
                    [EnvironmentVariable("THROTTLING_SEARCH_INCOMING_CIRCUIT_BREAKER")]
                    [Range(100, 10000)]
                    public int CircuitBreaker { get; init; } = 500;

                    /// <summary>
                    ///     Gets the limit for the number of files that can be returned in a single search request.
                    /// </summary>
                    [Argument(default, "throttling-search-incoming-response-file-limit")]
                    [EnvironmentVariable("THROTTLING_SEARCH_INCOMING_RESPONSE_FILE_LIMIT")]
                    [Range(100, 5000)]
                    public int ResponseFileLimit { get; init; } = 500;
                }
            }
        }

        /// <summary>
        ///     Metrics options.
        /// </summary>
        public class MetricsOptions
        {
            /// <summary>
            ///     Gets a value indicating whether the metrics endpoint should be enabled.
            /// </summary>
            [Argument(default, "metrics")]
            [EnvironmentVariable("METRICS")]
            [Description("enable metrics")]
            [RequiresRestart]
            public bool Enabled { get; init; } = false;

            /// <summary>
            ///     Gets the url for the metrics endpoint.
            /// </summary>
            [Argument(default, "metrics-url")]
            [EnvironmentVariable("METRICS_URL")]
            [Description("url for metrics")]
            [RequiresRestart]
            public string Url { get; init; } = "/metrics";

            /// <summary>
            ///     Gets metrics endpoint authentication options.
            /// </summary>
            [Validate]
            public MetricsAuthenticationOptions Authentication { get; init; } = new MetricsAuthenticationOptions();

            /// <summary>
            ///     Metrics endpoint authentication options.
            /// </summary>
            public class MetricsAuthenticationOptions
            {
                /// <summary>
                ///     Gets a value indicating whether authentication should be disabled.
                /// </summary>
                [Argument(default, "metrics-no-auth")]
                [EnvironmentVariable("METRICS_NO_AUTH")]
                [Description("disable authentication for metrics requests")]
                [RequiresRestart]
                public bool Disabled { get; init; } = false;

                /// <summary>
                ///     Gets the username for the metrics endpoint.
                /// </summary>
                [Argument(default, "metrics-username")]
                [EnvironmentVariable("METRICS_USERNAME")]
                [Description("username for metrics")]
                [StringLength(255, MinimumLength = 1)]
                [RequiresRestart]
                public string Username { get; init; } = Program.AppName;

                /// <summary>
                ///     Gets the password for the metrics endpoint.
                /// </summary>
                [Argument(default, "metrics-password")]
                [EnvironmentVariable("METRICS_PASSWORD")]
                [Description("password for metrics")]
                [StringLength(255, MinimumLength = 1)]
                [Secret]
                [RequiresRestart]
                public string Password { get; init; } = Program.AppName;
            }
        }

        /// <summary>
        ///     Soulseek client options.
        /// </summary>
        public class SoulseekOptions
        {
            /// <summary>
            ///     Gets the address of the Soulseek server.
            /// </summary>
            [Argument(default, "slsk-address")]
            [EnvironmentVariable("SLSK_ADDRESS")]
            [Description("address of the Soulseek server")]
            [RequiresReconnect]
            public string Address { get; init; } = "vps.slsknet.org";

            /// <summary>
            ///     Gets the port of the Soulseek server.
            /// </summary>
            [Argument(default, "slsk-port")]
            [EnvironmentVariable("SLSK_PORT")]
            [Description("port of the Soulseek server")]
            [RequiresReconnect]
            [Range(1024, 65535)]
            public int Port { get; init; } = 2271;

            /// <summary>
            ///     Gets the username for the Soulseek network.
            /// </summary>
            [Argument(default, "slsk-username")]
            [EnvironmentVariable("SLSK_USERNAME")]
            [Description("username for the Soulseek network")]
            [RequiresReconnect]
            public string Username { get; init; } = null;

            /// <summary>
            ///     Gets the password for the Soulseek network.
            /// </summary>
            [Argument(default, "slsk-password")]
            [EnvironmentVariable("SLSK_PASSWORD")]
            [Description("password for the Soulseek network")]
            [Secret]
            [RequiresReconnect]
            public string Password { get; init; } = null;

            /// <summary>
            ///     Gets the description of the Soulseek user.
            /// </summary>
            [Argument(default, "slsk-description")]
            [EnvironmentVariable("SLSK_DESCRIPTION")]
            [Description("user description for the Soulseek network")]
            public string Description { get; init; } = "A slskd user. https://github.com/slskd/slskd";

            /// <summary>
            ///     Gets the file path for the user's profile picture.
            /// </summary>
            [Argument(default, "slsk-picture")]
            [EnvironmentVariable("SLSK_PICTURE")]
            [Description("user picture for the Soulseek network")]
            [FileExists(FileAccess.Read)]
            public string Picture { get; init; } = null;

            /// <summary>
            ///     Gets the local IP address on which to listen for incoming connections.
            /// </summary>
            [Argument(default, "slsk-listen-ip-address")]
            [EnvironmentVariable("SLSK_LISTEN_IP_ADDRESS")]
            [Description("local IP address on which to listen for incoming connections")]
            [IPAddress]
            public string ListenIpAddress { get; init; } = "0.0.0.0";

            /// <summary>
            ///     Gets the port on which to listen for incoming connections.
            /// </summary>
            [Argument(default, "slsk-listen-port")]
            [EnvironmentVariable("SLSK_LISTEN_PORT")]
            [Description("port on which to listen for incoming connections")]
            [Range(1024, 65535)]
            public int ListenPort { get; init; } = 50300;

            /// <summary>
            ///     Gets the minimum diagnostic level.
            /// </summary>
            [Argument(default, "slsk-diag-level")]
            [EnvironmentVariable("SLSK_DIAG_LEVEL")]
            [Description("minimum diagnostic level (None, Warning, Info, Debug)")]
            [Enum(typeof(SoulseekDiagnostics.DiagnosticLevel))]
            [RequiresRestart]
            public string DiagnosticLevel { get; init; } = SoulseekDiagnostics.DiagnosticLevel.Info.ToString().ToLowerInvariant();

            /// <summary>
            ///     Gets options for the distributed network.
            /// </summary>
            [Validate]
            public DistributedNetworkOptions DistributedNetwork { get; init; } = new DistributedNetworkOptions();

            /// <summary>
            ///     Gets connection options.
            /// </summary>
            [Validate]
            public ConnectionOptions Connection { get; init; } = new ConnectionOptions();

            /// <summary>
            ///     Connection options.
            /// </summary>
            public class ConnectionOptions
            {
                /// <summary>
                ///     Gets connection timeout options.
                /// </summary>
                [Validate]
                public TimeoutOptions Timeout { get; init; } = new TimeoutOptions();

                /// <summary>
                ///     Gets connection buffer options.
                /// </summary>
                [Validate]
                public BufferOptions Buffer { get; init; } = new BufferOptions();

                /// <summary>
                ///     Gets connection proxy options.
                /// </summary>
                [Validate]
                public ProxyOptions Proxy { get; init; } = new ProxyOptions();

                /// <summary>
                ///     Gets the MTU to use for the server connection, or null to use the OS default.
                /// </summary>
                [Argument(default, "slsk-server-mtu")]
                [EnvironmentVariable("SLSK_SERVER_MTU")]
                [Description("MTU to use for the server connection")]
                [Range(576, 65535)]
                [RequiresReconnect]
                public int? Mtu { get; init; } = null;

                /// <summary>
                ///     Connection buffer options.
                /// </summary>
                public class BufferOptions
                {
                    /// <summary>
                    ///     Gets the connection read buffer size, in bytes.
                    /// </summary>
                    [Argument(default, "slsk-read-buffer")]
                    [EnvironmentVariable("SLSK_READ_BUFFER")]
                    [Description("read buffer size for connections")]
                    [Range(1024, int.MaxValue)]
                    public int Read { get; init; } = 16384;

                    /// <summary>
                    ///     Gets the connection write buffer size, in bytes.
                    /// </summary>
                    [Argument(default, "slsk-write-buffer")]
                    [EnvironmentVariable("SLSK_WRITE_BUFFER")]
                    [Description("write buffer size for connections")]
                    [Range(1024, int.MaxValue)]
                    public int Write { get; init; } = 16384;

                    /// <summary>
                    ///     Gets the read/write buffer size for transfers, in bytes.
                    /// </summary>
                    [Argument(default, "slsk-transfer-buffer")]
                    [EnvironmentVariable("SLSK_TRANSFER_BUFFER")]
                    [Description("read/write buffer size for transfers")]
                    [Range(81920, int.MaxValue)]
                    public int Transfer { get; init; } = 262144;

                    /// <summary>
                    ///     Gets the size of the queue for double buffered writes.
                    /// </summary>
                    [Argument(default, "slsk-write-queue")]
                    [EnvironmentVariable("SLSK_WRITE_QUEUE")]
                    [Description("queue size for double buffered writes")]
                    [Range(5, 5000)]
                    public int WriteQueue { get; init; } = 50;
                }

                /// <summary>
                ///     Connection timeout options.
                /// </summary>
                public class TimeoutOptions
                {
                    /// <summary>
                    ///     Gets the connection timeout value, in milliseconds.
                    /// </summary>
                    [Argument(default, "slsk-connection-timeout")]
                    [EnvironmentVariable("SLSK_CONNECTION_TIMEOUT")]
                    [Description("connection timeout, in milliseconds")]
                    [Range(1000, int.MaxValue)]
                    public int Connect { get; init; } = 10000;

                    /// <summary>
                    ///     Gets the connection inactivity timeout, in milliseconds.
                    /// </summary>
                    [Argument(default, "slsk-inactivity-timeout")]
                    [EnvironmentVariable("SLSK_INACTIVITY_TIMEOUT")]
                    [Description("connection inactivity timeout, in milliseconds")]
                    [Range(1000, int.MaxValue)]
                    public int Inactivity { get; init; } = 15000;

                    /// <summary>
                    ///     Gets the transfer connection timeout, in milliseconds.
                    /// </summary>
                    [Argument(default, "slsk-transfer-timeout")]
                    [EnvironmentVariable("SLSK_TRANSFER_TIMEOUT")]
                    [Description("transfer connection timeout, in milliseconds")]
                    [Range(30_000, int.MaxValue)]
                    public int Transfer { get; init; } = 60000;
                }

                /// <summary>
                ///     Connection proxy options.
                /// </summary>
                public class ProxyOptions : IValidatableObject
                {
                    /// <summary>
                    ///     Gets a value indicating whether the proxy is enabled.
                    /// </summary>
                    [Argument(default, "slsk-proxy")]
                    [EnvironmentVariable("SLSK_PROXY_ENABLED")]
                    [Description("enable connection proxy")]
                    public bool Enabled { get; init; } = false;

                    /// <summary>
                    ///     Gets the proxy address.
                    /// </summary>
                    [Argument(default, "slsk-proxy-address")]
                    [EnvironmentVariable("SLSK_PROXY_ADDRESS")]
                    [Description("connection proxy address")]
                    [StringLength(255, MinimumLength = 1)]
                    public string Address { get; init; }

                    /// <summary>
                    ///     Gets the proxy port.
                    /// </summary>
                    [Argument(default, "slsk-proxy-port")]
                    [EnvironmentVariable("SLSK_PROXY_PORT")]
                    [Description("connection proxy port")]
                    [Range(1, 65535)]
                    public int? Port { get; init; }

                    /// <summary>
                    ///     Gets the proxy username, if applicable.
                    /// </summary>
                    [Argument(default, "slsk-proxy-username")]
                    [EnvironmentVariable("SLSK_PROXY_USERNAME")]
                    [Description("connection proxy username")]
                    [StringLength(255, MinimumLength = 1)]
                    public string Username { get; init; }

                    /// <summary>
                    ///     Gets the proxy password, if applicable.
                    /// </summary>
                    [Argument(default, "slsk-proxy-password")]
                    [EnvironmentVariable("SLSK_PROXY_PASSWORD")]
                    [Description("connection proxy password")]
                    [StringLength(255, MinimumLength = 1)]
                    [Secret]
                    public string Password { get; init; }

                    /// <summary>
                    ///     Extended validation.
                    /// </summary>
                    /// <param name="validationContext"></param>
                    /// <returns></returns>
                    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                    {
                        var results = new List<ValidationResult>();

                        if (Enabled && string.IsNullOrWhiteSpace(Address))
                        {
                            results.Add(new ValidationResult($"The Enabled field is true, but no Address has been specified."));
                        }

                        if (Enabled && !Port.HasValue)
                        {
                            results.Add(new ValidationResult($"The Enabled field is true, but no Port has been specified."));
                        }

                        return results;
                    }
                }
            }

            /// <summary>
            ///     Distributed network options.
            /// </summary>
            public class DistributedNetworkOptions
            {
                /// <summary>
                ///     Gets a value indicating whether the distributed network should be disabled.
                /// </summary>
                [Argument(default, "slsk-no-dnet")]
                [EnvironmentVariable("SLSK_NO_DNET")]
                [Description("disable the distributed network")]
                public bool Disabled { get; init; } = false;

                /// <summary>
                ///     Gets a value indicating whether to accept distributed child connections.
                /// </summary>
                [Argument(default, "slsk-dnet-no-children")]
                [EnvironmentVariable("SLSK_DNET_NO_CHILDREN")]
                [Description("do not accept distributed children")]
                public bool DisableChildren { get; init; } = false;

                /// <summary>
                ///     Gets the distributed child connection limit.
                /// </summary>
                [Argument(default, "slsk-dnet-children")]
                [EnvironmentVariable("SLSK_DNET_CHILDREN")]
                [Description("max number of distributed children")]
                [Range(1, int.MaxValue)]
                public int ChildLimit { get; init; } = 25;

                /// <summary>
                ///     Gets a value indicating whether distributed network logging should be enabled.
                /// </summary>
                [Argument(default, "slsk-dnet-logging")]
                [EnvironmentVariable("SLSK_DNET_LOGGING")]
                [Description("enable distributed network logging")]
                public bool Logging { get; init; } = false;
            }
        }

        /// <summary>
        ///     Web server options.
        /// </summary>
        public class WebOptions
        {
            /// <summary>
            ///     Gets the HTTP listen port.
            /// </summary>
            [Argument('l', "http-port")]
            [EnvironmentVariable("HTTP_PORT")]
            [Description("HTTP listen port for web UI")]
            [Range(1, 65535)]
            [RequiresRestart]
            public int Port { get; init; } = 5030;

            /// <summary>
            ///     Gets the comma separated list of IPv4 or IPv6 IP addresses on which to listen for HTTP requests.
            /// </summary>
            [Argument(default, "http-ip-address")]
            [EnvironmentVariable("HTTP_IP_ADDRESS")]
            [Description("IP addresses on which to listen for HTTP requests")]
            [IPAddress(allowCommaSeparatedValues: true)]
            [RequiresRestart]
            public string IpAddress { get; init; }

            /// <summary>
            ///     Gets the HTTP listen unix domain socket (UDS) path.
            /// </summary>
            [Argument(default, "http-socket")]
            [EnvironmentVariable("HTTP_SOCKET")]
            [Description("HTTP listen unix domain socket (UDS) path for web UI")]
            [AbsolutePath(OperatingSystem.Current)]
            [NonTraversingPath]
            [RequiresRestart]
            public string Socket { get; init; }

            /// <summary>
            ///     Gets HTTPS options.
            /// </summary>
            [Validate]
            [RequiresRestart]
            public HttpsOptions Https { get; init; } = new HttpsOptions();

            /// <summary>
            ///     Gets the base url for web requests.
            /// </summary>
            [Argument(default, "url-base")]
            [EnvironmentVariable("URL_BASE")]
            [Description("base url for web requests")]
            [RequiresRestart]
            public string UrlBase { get; init; } = "/";

            /// <summary>
            ///     Gets the path to static web content.
            /// </summary>
            [Argument(default, "content-path")]
            [EnvironmentVariable("CONTENT_PATH")]
            [Description("path to static web content")]
            [StringLength(255, MinimumLength = 1)]
            [DirectoryExists(relativeToApplicationDirectory: true)]
            [RequiresRestart]
            public string ContentPath { get; init; } = "wwwroot";

            /// <summary>
            ///     Gets a value indicating whether HTTP request logging should be enabled.
            /// </summary>
            [Argument(default, "http-logging")]
            [EnvironmentVariable("HTTP_LOGGING")]
            [Description("enable http request logging")]
            [RequiresRestart]
            public bool Logging { get; init; } = false;

            /// <summary>
            ///     Gets authentication options.
            /// </summary>
            [Validate]
            public WebAuthenticationOptions Authentication { get; init; } = new WebAuthenticationOptions();

            /// <summary>
            ///      Gets CORS options.
            /// </summary>
            [Validate]
            public CorsOptions Cors { get; init; } = new CorsOptions();

            /// <summary>
            ///     Authentication options.
            /// </summary>
            public class WebAuthenticationOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets a value indicating whether authentication should be disabled.
                /// </summary>
                [Argument('X', "no-auth")]
                [EnvironmentVariable("NO_AUTH")]
                [Description("disable authentication for web requests")]
                [RequiresRestart]
                public bool Disabled { get; init; } = false;

                /// <summary>
                ///     Gets the username for the web UI.
                /// </summary>
                [Argument('u', "username")]
                [EnvironmentVariable("USERNAME")]
                [Description("username for web UI")]
                [StringLength(255, MinimumLength = 1)]
                public string Username { get; init; } = Program.AppName;

                /// <summary>
                ///     Gets the password for the web UI.
                /// </summary>
                [Argument('p', "password")]
                [EnvironmentVariable("PASSWORD")]
                [Description("password for web UI")]
                [StringLength(255, MinimumLength = 1)]
                [Secret]
                public string Password { get; init; } = Program.AppName;

                /// <summary>
                ///     Gets JWT options.
                /// </summary>
                [Validate]
                [RequiresRestart]
                public JwtOptions Jwt { get; init; } = new JwtOptions();

                /// <summary>
                ///     Gets the primary API key.  Defaults to 'Administrator' role and CIDR '0.0.0.0/0,::/0'.
                ///     role and CIDR can be supplied by prefixing the key with 'role=[role];cidr=[cidrs];[key]'.
                /// </summary>
                [Argument('k', "api-key")]
                [EnvironmentVariable("API_KEY")]
                [Description("primary API key value")]
                [Secret]
                [RequiresRestart]
                public string ApiKey { get; init; }

                /// <summary>
                ///     Gets API keys.
                /// </summary>
                [Validate]
                public Dictionary<string, ApiKeyOptions> ApiKeys { get; init; } = new Dictionary<string, ApiKeyOptions>();

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    var results = new List<ValidationResult>();

                    if (string.IsNullOrWhiteSpace(ApiKey))
                    {
                        return results;
                    }

                    var tuples = ApiKey.Split(';');

                    // if only one tuple is supplied, it's just the key, no role or list of CIDRs
                    if (tuples.Length == 1)
                    {
                        var key = tuples.FirstOrDefault();

                        if (key?.Length < 16 || key?.Length > 255)
                        {
                            results.Add(new ValidationResult("API key must be between 16 and 255 characters"));
                        }

                        return results;
                    }

                    /*
                        if multiple tuples are supplied, verify that:

                        * if a tuple starts with 'role=', it's defining a role and it must match one of the Role enum values
                        * if a tuple starts with 'cidr=', it's defining a list of CIDRs which need to be valid
                        * if a tuple doesn't start with a prefix, it's the API key itself and it must be between 16 and 255 characters
                    */
                    foreach (var tuple in tuples)
                    {
                        if (tuple.StartsWith("role=", StringComparison.OrdinalIgnoreCase))
                        {
                            var role = tuple.Split('=').LastOrDefault();

                            var roleResult = new EnumAttribute(typeof(Role), ignoreCase: true)
                                .GetValidationResult(role, new ValidationContext(this) { MemberName = nameof(ApiKey), DisplayName = "API key role" });

                            if (roleResult != ValidationResult.Success)
                            {
                                results.Add(new ValidationResult(roleResult.ErrorMessage));
                            }
                        }
                        else if (tuple.StartsWith("cidr=", StringComparison.OrdinalIgnoreCase))
                        {
                            var cidrs = tuple.Split('=').LastOrDefault();

                            foreach (var cidr in cidrs.Split(','))
                            {
                                try
                                {
                                    if (cidr.StartsWith("::ffff", StringComparison.OrdinalIgnoreCase))
                                    {
                                        throw new Exception("IPv4 mapped IPv6 addresses are not allowed");
                                    }

                                    _ = IPAddressRange.Parse(cidr);
                                }
                                catch (Exception ex)
                                {
                                    results.Add(new ValidationResult($"API key CIDR {cidr} is invalid: {ex.Message}"));
                                }
                            }
                        }
                        else if (tuple?.Length < 16 || tuple?.Length > 255)
                        {
                            results.Add(new ValidationResult("API key must be between 16 and 255 characters"));
                        }
                    }

                    return results;
                }

                /// <summary>
                ///     JWT options.
                /// </summary>
                public class JwtOptions
                {
                    /// <summary>
                    ///     Gets the key with which to sign JWTs.
                    /// </summary>
                    [Argument(default, "jwt-key")]
                    [EnvironmentVariable("JWT_KEY")]
                    [Description("JWT signing key")]
                    [StringLength(255, MinimumLength = 32)]
                    [Secret]
                    [RequiresRestart]
                    public string Key { get; init; } = Cryptography.Random.GetBytes(32).ToBase62();

                    /// <summary>
                    ///     Gets the TTL for JWTs, in milliseconds.
                    /// </summary>
                    [Argument(default, "jwt-ttl")]
                    [EnvironmentVariable("JWT_TTL")]
                    [Description("TTL for JWTs")]
                    [Range(3600000, int.MaxValue)]
                    [RequiresRestart]
                    public int Ttl { get; init; } = 604800000;
                }

                /// <summary>
                ///     API key options.
                /// </summary>
                public class ApiKeyOptions : IValidatableObject
                {
                    /// <summary>
                    ///     Gets the API key value.
                    /// </summary>
                    [Description("API key value")]
                    [StringLength(255, MinimumLength = 16)]
                    [Secret]
                    public string Key { get; init; }

                    /// <summary>
                    ///     Gets the role for the key.
                    /// </summary>
                    [Description("user role for the key; readonly, readwrite, administrator")]
                    [Enum(typeof(Role))]
                    public string Role { get; init; } = slskd.Authentication.Role.ReadOnly.ToString();

                    /// <summary>
                    ///     Gets the comma separated list of CIDRs that are authorized to use the key.
                    /// </summary>
                    [Description("optional; comma separated list of CIDRs that are authorized to use the key")]
                    public string Cidr { get; init; } = "0.0.0.0/0,::/0";

                    /// <summary>
                    ///     Extended validation.
                    /// </summary>
                    /// <param name="validationContext"></param>
                    /// <returns></returns>
                    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                    {
                        var results = new List<ValidationResult>();

                        foreach (var cidr in Cidr.Split(','))
                        {
                            try
                            {
                                if (cidr.StartsWith("::ffff", StringComparison.OrdinalIgnoreCase))
                                {
                                    throw new Exception("IPv4 mapped IPv6 addresses are not allowed");
                                }

                                _ = IPAddressRange.Parse(cidr);
                            }
                            catch (Exception ex)
                            {
                                results.Add(new ValidationResult($"CIDR {cidr} is invalid: {ex.Message}"));
                            }
                        }

                        return results;
                    }
                }
            }

            /// <summary>
            ///     HTTPS options.
            /// </summary>
            public class HttpsOptions
            {
                /// <summary>
                ///     Gets a value indicating whether HTTPS should be disabled.
                /// </summary>
                [Argument(default, "no-https")]
                [EnvironmentVariable("NO_HTTPS")]
                [Description("disable HTTPS")]
                [RequiresRestart]
                public bool Disabled { get; init; } = false;

                /// <summary>
                ///     Gets the HTTPS listen port.
                /// </summary>
                [Argument('L', "https-port")]
                [EnvironmentVariable("HTTPS_PORT")]
                [Description("HTTPS listen port for web UI")]
                [Range(1, 65535)]
                [RequiresRestart]
                public int Port { get; init; } = 5031;

                /// <summary>
                ///     Gets the comma separated list of IPv4 or IPv6 IP addresses on which to listen for HTTPS requests.
                /// </summary>
                [Argument(default, "https-ip-address")]
                [EnvironmentVariable("HTTPS_IP_ADDRESS")]
                [Description("IP addresses on which to listen for HTTPS requests")]
                [IPAddress(allowCommaSeparatedValues: true)]
                [RequiresRestart]
                public string IpAddress { get; init; }

                /// <summary>
                ///     Gets a value indicating whether HTTP requests should be redirected to HTTPS.
                /// </summary>
                [Argument('f', "force-https")]
                [EnvironmentVariable("HTTPS_FORCE")]
                [Description("redirect HTTP to HTTPS")]
                [RequiresRestart]
                public bool Force { get; init; } = false;

                /// <summary>
                ///     Gets TLS options.
                /// </summary>
                [Validate]
                public TlsOptions Tls { get; init; } = new TlsOptions();

                /// <summary>
                ///     Gets certificate options.
                /// </summary>
                [Validate]
                [RequiresRestart]
                public CertificateOptions Certificate { get; init; } = new CertificateOptions();

                /// <summary>
                ///     Certificate options.
                /// </summary>
                [X509Certificate]
                public class CertificateOptions
                {
                    /// <summary>
                    ///     Gets the path to the the X509 certificate .pfx file.
                    /// </summary>
                    [Argument(default, "https-cert-pfx")]
                    [EnvironmentVariable("HTTPS_CERT_PFX")]
                    [Description("path to X509 certificate .pfx")]
                    [FileExists(FileAccess.Read)]
                    [RequiresRestart]
                    public string Pfx { get; init; }

                    /// <summary>
                    ///     Gets the password for the X509 certificate.
                    /// </summary>
                    [Argument(default, "https-cert-password")]
                    [EnvironmentVariable("HTTPS_CERT_PASSWORD")]
                    [Description("X509 certificate password")]
                    [RequiresRestart]
                    [Secret]
                    public string Password { get; init; }
                }
            }

            /// <summary>
            ///     TLS Options.
            /// </summary>
            public class TlsOptions
            {
                /// <summary>
                ///     Gets a value indicating whether HTTPS connections should be restricted to TLS 1.3.
                /// </summary>
                [Argument(default, "https-force-tls13")]
                [EnvironmentVariable("HTTPS_FORCE_TLS13")]
                [Description("allow only TLS 1.3 for HTTPS")]
                [RequiresRestart]
                public bool ForceTls13 { get; init; } = false;
            }

            /// <summary>
            ///     CORS options.
            /// </summary>
            public class CorsOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets the list of CORS allowed origins.
                /// </summary>
                [Argument(default, "cors-allowed-origins")]
                [EnvironmentVariable("CORS_ALLOWED_ORIGINS")]
                [Description("list of allowed CORS origins")]
                [RequiresRestart]
                public string[] AllowedOrigins { get; init; } = null;

                /// <summary>
                ///     Gets a value indicating whether CORS requests may include credentials.
                /// </summary>
                [Argument(default, "cors-allow-credentials")]
                [EnvironmentVariable("CORS_ALLOW_CREDENTIALS")]
                [Description("allow CORS credentials for allowed origins")]
                [RequiresRestart]
                public bool AllowCredentials { get; init; } = false;

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    if (AllowedOrigins?.Contains("*") ?? false)
                    {
                        if (AllowedOrigins.Count(x => x == "*") > 1)
                        {
                            yield return new ValidationResult("Specify only one wildcard origin (\"*\")");
                        }

                        if (AllowedOrigins.Any(x => x != "*"))
                        {
                            yield return new ValidationResult("Specifying wildcard origin (\"*\") with other origins has no effect; remove either the wildcard or all non-wildcard origins");
                        }
                    }

                    foreach (var origin in (AllowedOrigins ?? []).Where(o => o != "*"))
                    {
                        if (origin.Contains('*'))
                        {
                            yield return new ValidationResult($"Origin {origin} must not contain a wildcard");
                        }

                        if (!Uri.TryCreate(origin, default(UriCreationOptions), out var o))
                        {
                            yield return new ValidationResult($"Origin {origin} is not a valid URI");
                            continue;
                        }

                        if (!o.IsAbsoluteUri)
                        {
                            yield return new ValidationResult($"Origin {origin} must be an absolute URI");
                        }

                        string[] validSchemes = ["http", "https"];

                        if (!validSchemes.Contains(o.Scheme, StringComparer.OrdinalIgnoreCase))
                        {
                            yield return new ValidationResult($"Origin {origin} must use the HTTP or HTTPS scheme");
                        }

                        var policy = new Microsoft.AspNetCore.Cors.Infrastructure.CorsPolicyBuilder().WithOrigins(origin).Build();
                        var browserOrigin = $"{o.Scheme}://{o.IdnHost}{(o.IsDefaultPort ? string.Empty : $":{o.Port}")}";

                        if (!policy.IsOriginAllowed(browserOrigin))
                        {
                            yield return new ValidationResult($"Origin {origin} is malformed and will never match a browser request; rewrite it as {browserOrigin}");
                        }
                    }

                    if ((AllowedOrigins is null || AllowedOrigins.Length == 0 || AllowedOrigins.Contains("*")) && AllowCredentials)
                    {
                        yield return new ValidationResult("Credentials can not be allowed while allowing all origins");
                    }
                }
            }
        }

        /// <summary>
        ///     Options for external integrations.
        /// </summary>
        public class IntegrationsOptions
        {
            /// <summary>
            ///     Gets VPN options.
            /// </summary>
            [Validate]
            public VpnOptions Vpn { get; init; } = new();

            /// <summary>
            ///     Gets webhook configuration.
            /// </summary>
            [Validate]
            public Dictionary<string, WebhookOptions> Webhooks { get; init; } = [];

            /// <summary>
            ///     Gets script configuration.
            /// </summary>
            [Validate]
            public Dictionary<string, ScriptOptions> Scripts { get; init; } = [];

            /// <summary>
            ///     Gets FTP options.
            /// </summary>
            [Validate]
            public FtpOptions Ftp { get; init; } = new FtpOptions();

            /// <summary>
            ///     Gets Pushbullet options.
            /// </summary>
            [Validate]
            public PushbulletOptions Pushbullet { get; init; } = new PushbulletOptions();

            /// <summary>
            ///     VPN options.
            /// </summary>
            public class VpnOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets a value indicating whether the VPN integration is enabled.
                /// </summary>
                [Argument(default, "vpn")]
                [EnvironmentVariable("VPN")]
                [Description("enable VPN integration")]
                [RequiresRestart]
                public bool Enabled { get; init; } = false;

                /// <summary>
                ///     Gets a value indicating whether the configured VPN supports dynamic port forwarding.
                /// </summary>
                [Argument(default, "vpn-port-forwarding")]
                [EnvironmentVariable("VPN_PORT_FORWARDING")]
                [Description("VPN supports dynamic port forwarding")]
                public bool PortForwarding { get; init; } = false;

                /// <summary>
                ///     Gets the rate at which to poll the configured VPN client for status updates, in milliseconds.
                /// </summary>
                [Argument(default, "vpn-polling-interval")]
                [EnvironmentVariable("VPN_POLLING_INTERVAL")]
                [Description("VPN client status polling interval")]
                [Range(500, int.MaxValue)]
                [RequiresRestart]
                public int PollingInterval { get; init; } = 2500;

                /// <summary>
                ///     Gets Gluetun options.
                /// </summary>
                [Validate]
                public GluetunVpnOptions Gluetun { get; init; } = new GluetunVpnOptions();

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    if (Enabled)
                    {
                        // as/if more VPN clients are added, update this logic to ensure that exactly one is configured
                        if (string.IsNullOrWhiteSpace(Gluetun?.Url))
                        {
                            yield return new ValidationResult("VPN is enabled but no client is configured");
                            yield break;
                        }

                        if (!Uri.TryCreate(Gluetun.Url, UriKind.Absolute, out _))
                        {
                            yield return new ValidationResult("The gluetun URL must be absolute, e.g. 'http://127.0.0.1:8000'");
                        }
                    }
                }

                /// <summary>
                ///     Gluetun options.
                /// </summary>
                public class GluetunVpnOptions
                {
                    /// <summary>
                    ///     Gets the Gluetun integration version.
                    /// </summary>
                    /// <remarks>
                    ///     Only v1 of the Gluetun API exists right now; this is to ease a transition if there's ever a v2.
                    /// </remarks>
                    [Range(1, 1)]
                    public int Version { get; init; } = 1;

                    /// <summary>
                    ///     Gets the fully qualified root URL for the Gluetun control server.
                    /// </summary>
                    [Argument(default, "vpn-gluetun-url")]
                    [EnvironmentVariable("VPN_GLUETUN_URL")]
                    [Description("URL for gluetun control server")]
                    public string Url { get; init; }

                    /// <summary>
                    ///     Gets the timeout for HTTP requests to the Gluetun control server, in milliseconds.
                    /// </summary>
                    [Argument(default, "vpn-gluetun-timeout")]
                    [EnvironmentVariable("VPN_GLUETUN_TIMEOUT")]
                    [Description("timeout for HTTP requests to gluetun control server")]
                    [Range(500, 10_000)]
                    public int Timeout { get; init; } = 1000;

                    /// <summary>
                    ///     Gets the username used for basic auth.
                    /// </summary>
                    [Argument(default, "vpn-gluetun-username")]
                    [EnvironmentVariable("VPN_GLUETUN_USERNAME")]
                    [Description("username for gluetun control server")]
                    public string Username { get; init; }

                    /// <summary>
                    ///     Gets the password used for basic auth.
                    /// </summary>
                    [Argument(default, "vpn-gluetun-password")]
                    [EnvironmentVariable("VPN_GLUETUN_PASSWORD")]
                    [Description("password for gluetun control server")]
                    [Secret]
                    public string Password { get; init; }

                    /// <summary>
                    ///     Gets the API key used for API key auth.
                    /// </summary>
                    [Argument(default, "vpn-gluetun-api-key")]
                    [EnvironmentVariable("VPN_GLUETUN_API_KEY")]
                    [Description("API key for gluetun control server")]
                    [Secret]
                    public string ApiKey { get; init; }
                }
            }

            /// <summary>
            ///     Webhook configuration.
            /// </summary>
            public class WebhookOptions
            {
                /// <summary>
                ///     Gets the list of Event types that trigger the webhook.
                /// </summary>
                [Enum(typeof(EventType))]
                public string[] On { get; init; } = Array.Empty<string>();

                /// <summary>
                ///     Gets details about the webhook call.
                /// </summary>
                [Validate]
                public WebhookHttpOptions Call { get; init; } = new WebhookHttpOptions();

                /// <summary>
                ///     Gets the time to wait before timing out, in milliseconds.
                /// </summary>
                [Range(500, int.MaxValue)]
                public int Timeout { get; init; } = 5000;

                /// <summary>
                ///     Gets the retry configuration.
                /// </summary>
                [Validate]
                public RetryOptions Retry { get; init; } = new RetryOptions();
            }

            /// <summary>
            ///     Webhook HTTP options.
            /// </summary>
            public class WebhookHttpOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets the fully qualified URL for the webhook.
                /// </summary>
                [NotNullOrWhiteSpace]
                [Secret]
                public string Url { get; init; }

                /// <summary>
                ///     Gets the HTTP headers to include with the webhook.
                /// </summary>
                [Validate]
                public WebhookHttpHeader[] Headers { get; init; } = [];

                /// <summary>
                ///     Gets a value indicating whether HTTPS certificate errors should be ignored.
                /// </summary>
                public bool IgnoreCertificateErrors { get; init; } = false;

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    if (!Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        yield return new ValidationResult($"The {nameof(Url)} field must contain a fully qualified URL, including protocol (e.g. http:// or https://)");
                    }
                }
            }

            /// <summary>
            ///     Webhook HTTP header configuration.
            /// </summary>
            public class WebhookHttpHeader
            {
                /// <summary>
                ///     Gets the name of the header.
                /// </summary>
                [NotNullOrWhiteSpace]
                public string Name { get; init; }

                /// <summary>
                ///     Gets the header's value.
                /// </summary>
                [Secret]
                public string Value { get; init; }
            }

            /// <summary>
            ///     Retry configuration.
            /// </summary>
            public class RetryOptions
            {
                /// <summary>
                ///     Gets the number of attempts to make before failing.
                /// </summary>
                [Range(1, int.MaxValue)]
                public int Attempts { get; init; } = 1;
            }

            /// <summary>
            ///     Script configuration.
            /// </summary>
            public class ScriptOptions
            {
                /// <summary>
                ///     Gets the list of Event types that trigger the script.
                /// </summary>
                [Enum(typeof(EventType))]
                public string[] On { get; init; } = Array.Empty<string>();

                /// <summary>
                ///     Gets the shell script to invoke.
                /// </summary>
                public ScriptRunOptions Run { get; init; } = new ScriptRunOptions();
            }

            /// <summary>
            ///     Script run options.
            /// </summary>
            public class ScriptRunOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets the shell command to run.
                /// </summary>
                [Secret]
                public string Command { get; init; }

                /// <summary>
                ///     Gets the executable to start.
                /// </summary>
                public string Executable { get; init; }

                /// <summary>
                ///     Gets the arguments to pass to the executable.
                /// </summary>
                /// <remarks>
                ///     Mutually exclusive with <see cref="Arglist"/>.
                /// </remarks>
                [Secret]
                public string Args { get; init; }

                /// <summary>
                ///     Gets the list of arguments to pass to the executable.
                /// </summary>
                /// <remarks>
                ///     Mutually exclusive with <see cref="Args"/>.
                /// </remarks>
                public string[] Arglist { get; init; } = null;

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    var cmdIsSet = !string.IsNullOrWhiteSpace(Command);
                    var exeIsSet = !string.IsNullOrWhiteSpace(Executable);

                    if ((cmdIsSet && exeIsSet) || (!cmdIsSet && !exeIsSet))
                    {
                        yield return new ValidationResult($"One and only one of the fields {nameof(Command)} or {nameof(Executable)} may be specified for a single script. If you intend to use the system shell, omit 'executable'. If you intend to use an executable other than the system shell, omit 'command' and specify either 'args' or 'args_list'.");
                    }

                    var argsIsSet = !string.IsNullOrWhiteSpace(Args);
                    var argsListIsSet = Arglist is not null;

                    if (argsIsSet && argsListIsSet)
                    {
                        yield return new ValidationResult($"Only one of the fields {nameof(Args)} or {nameof(Arglist)} may be specified for a single script. Specify 'args' if you intend to construct a single quoted string yourself, and specify 'args_list' if you'd like slskd to handle quoting for you.");
                    }
                }
            }

            /// <summary>
            ///     FTP options.
            /// </summary>
            public class FtpOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets a value indicating whether the FTP integration is enabled.
                /// </summary>
                [Argument(default, "ftp")]
                [EnvironmentVariable("FTP")]
                [Description("enable FTP integration")]
                public bool Enabled { get; init; }

                /// <summary>
                ///     Gets the FTP address.
                /// </summary>
                [Argument(default, "ftp-address")]
                [EnvironmentVariable("FTP_ADDRESS")]
                [Description("FTP address")]
                public string Address { get; init; }

                /// <summary>
                ///     Gets the FTP port.
                /// </summary>
                [Argument(default, "ftp-port")]
                [EnvironmentVariable("FTP_PORT")]
                [Description("FTP port")]
                [Range(1, 65535)]
                public int Port { get; init; } = 21;

                /// <summary>
                ///     Gets the FTP encryption mode.
                /// </summary>
                [Argument(default, "ftp-encryption-mode")]
                [EnvironmentVariable("FTP_ENCRYPTION_MODE")]
                [Description("FTP encryption mode; none, implicit, explicit, auto")]
                [Enum(typeof(FtpEncryptionMode))]
                public string EncryptionMode { get; init; } = FtpEncryptionMode.Auto.ToString().ToLowerInvariant();

                /// <summary>
                ///     Gets a value indicating whether FTP certificate errors should be ignored.
                /// </summary>
                [Argument(default, "ftp-ignore-certificate-errors")]
                [EnvironmentVariable("FTP_IGNORE_CERTIFICATE_ERRORS")]
                [Description("ignore FTP certificate errors")]
                public bool IgnoreCertificateErrors { get; init; } = false;

                /// <summary>
                ///     Gets the FTP username.
                /// </summary>
                [Argument(default, "ftp-username")]
                [EnvironmentVariable("FTP_USERNAME")]
                [Description("FTP username")]
                public string Username { get; init; }

                /// <summary>
                ///     Gets the FTP password.
                /// </summary>
                [Argument(default, "ftp-password")]
                [EnvironmentVariable("FTP_PASSWORD")]
                [Description("FTP password")]
                [Secret]
                public string Password { get; init; }

                /// <summary>
                ///     Gets the remote path for uploads.
                /// </summary>
                [Argument(default, "ftp-remote-path")]
                [EnvironmentVariable("FTP_REMOTE_PATH")]
                [Description("remote path for FTP uploads")]
                public string RemotePath { get; init; } = "/";

                /// <summary>
                ///     Gets a value indicating whether existing files should be overwritten.
                /// </summary>
                [Argument(default, "ftp-overwrite-existing")]
                [EnvironmentVariable("FTP_OVERWRITE_EXISTING")]
                [Description("overwrite existing files when uploading to FTP")]
                public bool OverwriteExisting { get; init; } = true;

                /// <summary>
                ///     Gets the connection timeout value, in milliseconds.
                /// </summary>
                [Argument(default, "ftp-connection-timeout")]
                [EnvironmentVariable("FTP_CONNECTION_TIMEOUT")]
                [Description("FTP connection timeout, in milliseconds")]
                [Range(0, int.MaxValue)]
                public int ConnectionTimeout { get; init; } = 5000;

                /// <summary>
                ///     Gets the number of times failing uploads will be retried.
                /// </summary>
                [Argument(default, "ftp-retry-attempts")]
                [EnvironmentVariable("FTP_RETRY_ATTEMPTS")]
                [Description("number of times failing FTP uploads will be retried")]
                [Range(0, 5)]
                public int RetryAttempts { get; init; } = 3;

                /// <summary>
                ///     Extended validation.
                /// </summary>
                /// <param name="validationContext"></param>
                /// <returns></returns>
                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    var results = new List<ValidationResult>();

                    if (Enabled && string.IsNullOrWhiteSpace(Address))
                    {
                        results.Add(new ValidationResult($"The Enabled field is true, but no Address has been specified."));
                    }

                    return results;
                }
            }

            /// <summary>
            ///     Pushbullet options.
            /// </summary>
            public class PushbulletOptions : IValidatableObject
            {
                /// <summary>
                ///     Gets a value indicating whether the Pushbullet integration is enabled.
                /// </summary>
                [Argument(default, "pushbullet")]
                [EnvironmentVariable("PUSHBULLET")]
                [Description("enable Pushbullet integration")]
                public bool Enabled { get; init; } = false;

                /// <summary>
                ///     Gets the Pushbullet API access token.
                /// </summary>
                [Argument(default, "pushbullet-token")]
                [EnvironmentVariable("PUSHBULLET_ACCESS_TOKEN")]
                [Description("Pushbullet access token")]
                [Secret]
                public string AccessToken { get; init; }

                /// <summary>
                ///     Gets the prefix for Pushbullet notification titles.
                /// </summary>
                [Argument(default, "pushbullet-prefix")]
                [EnvironmentVariable("PUSHBULLET_NOTIFICATION_PREFIX")]
                [Description("prefix for Pushbullet notification titles")]
                public string NotificationPrefix { get; init; } = "From slskd:";

                /// <summary>
                ///     Gets a value indicating whether a Pushbullet notification should be sent when a private message is received.
                /// </summary>
                [Argument(default, "pushbullet-notify-on-pm")]
                [EnvironmentVariable("PUSHBULLET_NOTIFY_ON_PRIVATE_MESSAGE")]
                [Description("send Pushbullet notifications when private messages are received")]
                public bool NotifyOnPrivateMessage { get; init; } = true;

                /// <summary>
                ///     Gets a value indicating whether a Pushbullet notification should be sent when the currently logged
                ///     in user's username is mentioned in a room.
                /// </summary>
                [Argument(default, "pushbullet-notify-on-room-mention")]
                [EnvironmentVariable("PUSHBULLET_NOTIFY_ON_ROOM_MENTION")]
                [Description("send Pushbullet notifications when your username is mentioned in a room")]
                public bool NotifyOnRoomMention { get; init; } = true;

                /// <summary>
                ///     Gets the number of times failing Pushbullet notifications will be retried.
                /// </summary>
                [Argument(default, "pushbullet-retry-attempts")]
                [EnvironmentVariable("PUSHBULLET_RETRY_ATTEMPTS")]
                [Description("number of times failing Pushbullet notifications will be retried")]
                [Range(0, 5)]
                public int RetryAttempts { get; init; } = 3;

                /// <summary>
                ///     Gets the cooldown time for Pushbullet notifications, in milliseconds.
                /// </summary>
                [Argument(default, "pushbullet-cooldown")]
                [EnvironmentVariable("PUSHBULLET_COOLDOWN_TIME")]
                [Description("cooldown time for Pushbullet notifications, in milliseconds")]
                public int CooldownTime { get; init; } = 900000; // 15 minutes

                /// <summary>
                ///     Extended validation.
                /// </summary>
                /// <param name="validationContext"></param>
                /// <returns></returns>
                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
                {
                    var results = new List<ValidationResult>();

                    if (Enabled && string.IsNullOrWhiteSpace(AccessToken))
                    {
                        results.Add(new ValidationResult($"The Enabled field is true, but no AccessToken has been specified."));
                    }

                    return results;
                }
            }
        }
    }
}