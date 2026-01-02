// Program.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Opc.Ua;
using Opc.Ua.Configuration;
using Opc.Ua.Server;

namespace MTPSimulator
{
    internal class Program
    {
        static async Task<int> Main(string[] args)
        {
            Console.Title = "MTPSimulator - AML driven OPC UA Server";
            Console.WriteLine("=== MTPSimulator OPC UA Server ===");

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var amlFolder = Path.Combine(baseDir, "AMLFiles");
            Directory.CreateDirectory(amlFolder);
            Console.WriteLine($"AML folder: {amlFolder} (place .aml files here)");

            // PKI directories
            var pkiBase = Path.Combine(baseDir, "pki");
            var pkiOwn = Path.Combine(pkiBase, "own");
            var pkiTrusted = Path.Combine(pkiBase, "trusted");
            var pkiIssuers = Path.Combine(pkiBase, "issuers");
            var pkiRejected = Path.Combine(pkiBase, "rejected");

            Directory.CreateDirectory(pkiBase);
            Directory.CreateDirectory(pkiOwn);
            Directory.CreateDirectory(pkiTrusted);
            Directory.CreateDirectory(pkiIssuers);
            Directory.CreateDirectory(pkiRejected);

            var config = new ApplicationConfiguration
            {
                ApplicationName = "MTPSimulator",
                ApplicationUri = $"urn:{System.Net.Dns.GetHostName()}:MTPSimulator",
                ApplicationType = ApplicationType.Server,
                ServerConfiguration = new ServerConfiguration
                {
                    BaseAddresses =
                    {
                        "opc.tcp://localhost:4841/MTPSimulator",
                        "opc.tcp://127.0.0.1:4842/MTPSimulator"
                    }
                },
                SecurityConfiguration = new SecurityConfiguration
                {
                    ApplicationCertificate = new CertificateIdentifier
                    {
                        StoreType = "Directory",
                        StorePath = pkiOwn,
                        SubjectName = "CN=MTPSimulator"
                    },
                    TrustedPeerCertificates = new CertificateTrustList
                    {
                        StoreType = "Directory",
                        StorePath = pkiTrusted
                    },
                    TrustedIssuerCertificates = new CertificateTrustList
                    {
                        StoreType = "Directory",
                        StorePath = pkiIssuers
                    },
                    RejectedCertificateStore = new CertificateTrustList
                    {
                        StoreType = "Directory",
                        StorePath = pkiRejected
                    },
                    AutoAcceptUntrustedCertificates = true,
                    AddAppCertToTrustedStore = false
                },
                TransportQuotas = new TransportQuotas { OperationTimeout = 15000 },
                TraceConfiguration = new TraceConfiguration()
            };

            try
            {
                await config.ValidateAsync(ApplicationType.Server);
                Console.WriteLine("[INFO] Configuration validated.");
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FATAL] Configuration validation failed:");
                Console.WriteLine(ex.ToString());
                return -1;
            }

            X509Certificate2 appCert;
            try
            {
                var pfxFiles = Directory.GetFiles(pkiOwn, "*.pfx");
                if (pfxFiles.Length > 0)
                {
                    var pfxPath = pfxFiles.OrderByDescending(File.GetLastWriteTimeUtc).First();
                    Console.WriteLine($"[INFO] Found existing certificate: {Path.GetFileName(pfxPath)}. Loading...");
                    appCert = new X509Certificate2(pfxPath, (string?)null, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);
                    config.SecurityConfiguration.ApplicationCertificate.Certificate = appCert;
                }
                else
                {
                    Console.WriteLine("[INFO] No .pfx found — creating new self-signed certificate...");
                    appCert = CreateSelfSignedCertificate("CN=MTPSimulator", System.Net.Dns.GetHostName(), config.ApplicationUri, 2048, 5);
                    var pfxBytes = appCert.Export(X509ContentType.Pfx);
                    var pfxFile = Path.Combine(pkiOwn, "MTPSimulator.pfx");
                    File.WriteAllBytes(pfxFile, pfxBytes);
                    config.SecurityConfiguration.ApplicationCertificate.Certificate = new X509Certificate2(pfxBytes, (string?)null, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);
                    Console.WriteLine($"[INFO] Created and saved certificate to: {pfxFile}");
                }

                // null-forgiving: ValidateAsync ensured a certificate exists
                Console.WriteLine($"[INFO] Using certificate: {config.SecurityConfiguration.ApplicationCertificate.Certificate!.Subject} (thumbprint {config.SecurityConfiguration.ApplicationCertificate.Certificate!.Thumbprint})");
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FATAL] Failed to create or load application certificate:");
                Console.WriteLine(ex.ToString());
                return -2;
            }

            var application = new ApplicationInstance
            {
                ApplicationName = config.ApplicationName,
                ApplicationType = ApplicationType.Server,
                ApplicationConfiguration = config
            };

            var server = new MtpServer(amlFolder);
            try
            {
                Console.WriteLine("[INFO] Starting OPC UA server...");
                await application.StartAsync(server).ConfigureAwait(false);
                Console.WriteLine("[INFO] Server started. Listening addresses:");
                foreach (var addr in config.ServerConfiguration.BaseAddresses)
                    Console.WriteLine($" - {addr}");
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FATAL] Server failed to start. Likely a port conflict:");
                Console.WriteLine(ex.ToString());
                Console.WriteLine("[INFO] Change BaseAddresses in Program.cs to free ports.");
                return -3;
            }

            // Interactive console loop for create/delete commands
            _ = Task.Run(() =>
            {
                Console.WriteLine("[INFO] Interactive console started. Type 'help' for commands.");
                while (true)
                {
                    try
                    {
                        var line = Console.ReadLine();
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        var parts = SplitCommandLine(line).ToArray();
                        if (parts.Length == 0) continue;
                        var cmd = parts[0].ToLowerInvariant();

                        if (cmd == "create")
                        {
                            // Usage:
                            // create <parentBrowseName> <browseName> <displayName> <datatype> <initialValue>
                            // datatype: int|double|byte|bool|string
                            if (parts.Length < 6)
                            {
                                Console.WriteLine("Usage: create <parentBrowseName> <browseName> <displayName> <datatype> <initialValue>");
                                continue;
                            }

                            var parent = parts[1];
                            var browse = parts[2];
                            var display = parts[3];
                            var dtype = parts[4].ToLowerInvariant();
                            var valStr = parts[5];

                            NodeId dataType = dtype switch
                            {
                                "int" or "int32" => DataTypeIds.Int32,
                                "double" => DataTypeIds.Double,
                                "byte" => DataTypeIds.Byte,
                                "bool" or "boolean" => DataTypeIds.Boolean,
                                _ => DataTypeIds.String
                            };

                            object initVal = dataType == DataTypeIds.Int32 ? int.Parse(valStr)
                                          : dataType == DataTypeIds.Double ? double.Parse(valStr)
                                          : dataType == DataTypeIds.Byte ? byte.Parse(valStr)
                                          : dataType == DataTypeIds.Boolean ? bool.Parse(valStr)
                                          : valStr;

                            var mtpServer = server as MtpServer;
                            var nm = mtpServer?.NodeManager;
                            if (nm != null)
                            {
                                nm.CreateVariableNode(parent, browse, display, dataType, initVal);
                            }
                            else Console.WriteLine("[WARN] NodeManager not available yet.");
                        }
                        else if (cmd == "delete")
                        {
                            // Usage: delete <nodeIdString>  (nodeId string as created/printed, excluding namespace part)
                            if (parts.Length < 2)
                            {
                                Console.WriteLine("Usage: delete <nodeIdString>");
                                continue;
                            }

                            var idStr = parts[1];
                            var mtpServer = server as MtpServer;
                            var nm = mtpServer?.NodeManager;
                            if (nm == null)
                            {
                                Console.WriteLine("[WARN] NodeManager not available yet.");
                                continue;
                            }

                            // Try with server namespace index first
                            bool ok = nm.DeleteNode(new NodeId(idStr, nm.NamespaceIndex));
                            if (!ok)
                            {
                                // Try with no namespace
                                ok = nm.DeleteNode(new NodeId(idStr));
                            }
                            if (!ok)
                                Console.WriteLine($"[WARN] Failed to delete {idStr}. Node not found.");
                        }
                        else if (cmd == "list")
                        {
                            var mtpServer = server as MtpServer;
                            var nm = mtpServer?.NodeManager;
                            if (nm == null) { Console.WriteLine("[WARN] NodeManager not available yet."); continue; }
                            nm.PrintKnownNodes();
                        }
                        else if (cmd == "help")
                        {
                            Console.WriteLine("Commands:");
                            Console.WriteLine(" create <parentBrowseName> <browseName> <displayName> <datatype> <initialValue>");
                            Console.WriteLine("    e.g.: create MTP_Equipment TempSensor \"Room Temp\" double 25.0");
                            Console.WriteLine(" delete <nodeIdString>");
                            Console.WriteLine(" list         - list known variable nodes");
                            Console.WriteLine(" help");
                        }
                        else
                        {
                            Console.WriteLine("Unknown command. Type 'help' for commands.");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[ERROR] Console command: {ex.Message}");
                    }
                }
            });

            var stopEvent = new ManualResetEvent(false);
            Console.CancelKeyPress += (s, e) =>
            {
                e.Cancel = true;
                stopEvent.Set();
            };
            stopEvent.WaitOne();

            try
            {
                Console.WriteLine("[INFO] Stopping server...");
                server.Stop();
                Console.WriteLine("[INFO] Server stopped.");
            }
            catch (Exception ex)
            {
                Console.WriteLine("[WARN] Exception while stopping server:");
                Console.WriteLine(ex.ToString());
            }

            return 0;
        }

        private static X509Certificate2 CreateSelfSignedCertificate(string subjectName, string dnsName, string applicationUri, int keySize = 2048, int lifetimeYears = 5)
        {
            using var rsa = RSA.Create(keySize);
            var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
            var sanBuilder = new SubjectAlternativeNameBuilder();
            sanBuilder.AddDnsName(dnsName);
            try { sanBuilder.AddUri(new Uri(applicationUri)); } catch { }
            req.CertificateExtensions.Add(sanBuilder.Build());
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
            var notBefore = DateTimeOffset.UtcNow.AddMinutes(-5);
            var notAfter = notBefore.AddYears(lifetimeYears);
            var cert = req.CreateSelfSigned(notBefore, notAfter);
            return new X509Certificate2(cert.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);
        }

        private static IEnumerable<string> SplitCommandLine(string commandLine)
        {
            var sb = new System.Text.StringBuilder();
            bool inQuotes = false;
            foreach (var ch in commandLine)
            {
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    continue;
                }
                if (char.IsWhiteSpace(ch) && !inQuotes)
                {
                    if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                }
                else sb.Append(ch);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }
    }

    public class MtpServer : StandardServer
    {
        private readonly string _amlFolder;
        private MtpNodeManager? _nodeManager;

        public MtpServer(string amlFolder) => _amlFolder = amlFolder;

        protected override MasterNodeManager CreateMasterNodeManager(IServerInternal server, ApplicationConfiguration configuration)
        {
            _nodeManager = new MtpNodeManager(server, configuration, _amlFolder);
            var nodeManagers = new List<INodeManager2> { _nodeManager };
            return new MasterNodeManager(server, configuration, null, nodeManagers.ToArray());
        }

        // Expose the node manager so Main() or other code can call Create/Delete methods.
        public MtpNodeManager? NodeManager => _nodeManager;
    }

    public class MtpNodeManager : CustomNodeManager2
    {
        private readonly string _amlFolder;
        private readonly List<BaseDataVariableState> _variables = new();
        private readonly Dictionary<string, FolderState> _equipmentFolders = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new();
        private readonly HashSet<BaseDataVariableState> _userWritten = new();

        public MtpNodeManager(IServerInternal server, ApplicationConfiguration config, string amlFolder)
            : base(server, config, "http://yourcompany.com/MTPSimulator/")
        {
            _amlFolder = amlFolder;
            SystemContext.NodeIdFactory = this;
        }

        public override void CreateAddressSpace(IDictionary<NodeId, IList<IReference>> externalReferences)
        {
            lock (_lock)
            {
                try
                {
                    var root = CreateFolder(null, "MTP_Equipment", "MTP Equipment", externalReferences);
                    AddPredefinedNode(SystemContext, root);

                    foreach (var file in Directory.GetFiles(_amlFolder, "*.aml"))
                    {
                        string fileName = Path.GetFileNameWithoutExtension(file);

                        // Create folder for this AML file (PEA)
                        var peaFolder = CreateFolder(root, SanitizeBrowseName(fileName), fileName, null);
                        root.AddChild(peaFolder);
                        AddPredefinedNode(SystemContext, peaFolder);

                        // Load contents inside this folder
                        LoadAmlFile(file, peaFolder);
                    }

                    StartSimulation();
                    Console.WriteLine("[INFO] Address space created.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ERROR] CreateAddressSpace: {ex}");
                }
            }
        }

        private void LoadAmlFile(string path, FolderState parentFolder)
        {
            lock (_lock)
            {
                XDocument doc;
                try { doc = XDocument.Load(path); } catch { return; }

                var internalElements = doc.Descendants().Where(x => x.Name.LocalName == "InternalElement");
                foreach (var elem in internalElements)
                {
                    string equipmentName = (string?)elem.Attribute("Name") ?? "UnnamedEquipment";
                    string equipmentKey = $"{Path.GetFileNameWithoutExtension(path)}::{equipmentName}";

                    if (!_equipmentFolders.TryGetValue(equipmentKey, out var folder))
                    {
                        folder = CreateFolder(parentFolder, SanitizeBrowseName(equipmentName), equipmentName, null);
                        parentFolder.AddChild(folder);
                        AddPredefinedNode(SystemContext, folder);
                        _equipmentFolders[equipmentKey] = folder;
                    }

                    foreach (var attr in elem.Elements().Where(x => x.Name.LocalName == "Attribute"))
                    {
                        string attrName = (string?)attr.Attribute("Name") ?? "Attribute";
                        string declaredType = (string?)attr.Attribute("DataType") ?? string.Empty;

                        var valueElement = attr.Descendants().FirstOrDefault(x => x.Name.LocalName == "Value");
                        string valueStr = valueElement?.Value ?? string.Empty;

                        var nodeId = new NodeId($"{equipmentKey}::{attrName}", NamespaceIndex);
                        if (_variables.Any(v => v.NodeId == nodeId)) continue;

                        NodeId dataType;
                        object initValue;

                        // Step 1: If DataType explicitly declared, enforce it
                        switch (declaredType.ToLowerInvariant())
                        {
                            case "int":
                            case "int32":
                                dataType = DataTypeIds.Int32;
                                if (int.TryParse(valueStr, out int ival))
                                    initValue = ival;
                                else
                                    initValue = 0; // default
                                break;

                            case "byte":
                                dataType = DataTypeIds.Byte;
                                if (byte.TryParse(valueStr, out byte bval))
                                    initValue = bval;
                                else
                                    initValue = (byte)0;
                                break;

                            case "bool":
                            case "boolean":
                                dataType = DataTypeIds.Boolean;
                                if (bool.TryParse(valueStr, out bool boolVal))
                                    initValue = boolVal;
                                else
                                    initValue = false;
                                break;

                            case "double":
                                dataType = DataTypeIds.Double;
                                if (double.TryParse(valueStr, out double dval))
                                    initValue = dval;
                                else
                                    initValue = 0.0;
                                break;

                            case "string":
                                dataType = DataTypeIds.String;
                                initValue = !string.IsNullOrWhiteSpace(valueStr) ? valueStr : $"{attrName}_default";
                                break;

                            default:
                                // Auto-detect if datatype not specified
                                if (int.TryParse(valueStr, out int autoI))
                                {
                                    dataType = DataTypeIds.Int32;
                                    initValue = autoI;
                                }
                                else if (byte.TryParse(valueStr, out byte autoB))
                                {
                                    dataType = DataTypeIds.Byte;
                                    initValue = autoB;
                                }
                                else if (bool.TryParse(valueStr, out bool autoBool))
                                {
                                    dataType = DataTypeIds.Boolean;
                                    initValue = autoBool;
                                }
                                else if (double.TryParse(valueStr, out double autoD))
                                {
                                    dataType = DataTypeIds.Double;
                                    initValue = autoD;
                                }
                                else
                                {
                                    dataType = DataTypeIds.String;
                                    initValue = !string.IsNullOrWhiteSpace(valueStr) ? valueStr : $"{attrName}_default";
                                }
                                break;
                        }

                        // Ensure no null values
                        if (initValue == null)
                        {
                            if (dataType == DataTypeIds.Int32) initValue = 0;
                            else if (dataType == DataTypeIds.Byte) initValue = (byte)0;
                            else if (dataType == DataTypeIds.Boolean) initValue = false;
                            else if (dataType == DataTypeIds.Double) initValue = 0.0;
                            else initValue = $"{attrName}_default";
                        }

                        var variable = new BaseDataVariableState(folder)
                        {
                            NodeId = nodeId,
                            BrowseName = new QualifiedName(SanitizeBrowseName(attrName), NamespaceIndex),
                            DisplayName = new LocalizedText(attrName),
                            TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
                            DataType = dataType,
                            ValueRank = ValueRanks.Scalar,
                            AccessLevel = AccessLevels.CurrentReadOrWrite,
                            UserAccessLevel = AccessLevels.CurrentReadOrWrite,
                            Value = initValue,
                            StatusCode = StatusCodes.Good,
                            Timestamp = DateTime.UtcNow
                        };

                        variable.OnSimpleWriteValue = (ISystemContext context, NodeState node, ref object value) =>
                        {
                            lock (_lock)
                            {
                                try
                                {
                                    // validate type on write
                                    object safeValue = initValue;
                                    if (dataType == DataTypeIds.Int32 && value is int) safeValue = value;
                                    else if (dataType == DataTypeIds.Byte && value is byte) safeValue = value;
                                    else if (dataType == DataTypeIds.Boolean && value is bool) safeValue = value;
                                    else if (dataType == DataTypeIds.Double && value is double) safeValue = value;
                                    else if (dataType == DataTypeIds.String && value is string) safeValue = value;
                                    else
                                    {
                                        Console.WriteLine($"[WARN] Type mismatch on write for {attrName}, resetting to default.");
                                        // revert to default if wrong type written
                                    }

                                    variable.Value = safeValue;
                                    variable.Timestamp = DateTime.UtcNow;
                                    variable.StatusCode = StatusCodes.Good;
                                    variable.ClearChangeMasks(SystemContext, false);
                                    _userWritten.Add(variable);
                                    Console.WriteLine($"[WRITE] {variable.DisplayName} updated to {variable.Value}");
                                }
                                catch { }
                            }
                            return ServiceResult.Good;
                        };

                        folder.AddChild(variable);
                        AddPredefinedNode(SystemContext, variable);
                        _variables.Add(variable);
                    }
                }
            }
        }

        private void StartSimulation()
        {
            _ = Task.Run(async () =>
            {
                var rand = new Random();
                while (true)
                {
                    lock (_lock)
                    {
                        foreach (var v in _variables)
                        {
                            try
                            {
                                if (_userWritten.Contains(v)) continue;

                                if (v.DataType == DataTypeIds.Double)
                                {
                                    double newVal = v.Value is double cur ? cur + (rand.NextDouble() * 4 - 2) : 0.0;
                                    v.Value = Math.Max(0.0, newVal);
                                }
                                else if (v.DataType == DataTypeIds.Int32)
                                {
                                    int newVal = v.Value is int cur ? cur + rand.Next(-5, 6) : 0;
                                    v.Value = newVal;
                                }
                                else if (v.DataType == DataTypeIds.Byte)
                                {
                                    v.Value = (byte)rand.Next(0, 256);
                                }
                                else if (v.DataType == DataTypeIds.Boolean)
                                {
                                    v.Value = rand.Next(0, 2) == 0;
                                }
                                else
                                {
                                    v.Value = $"{v.DisplayName.Text}_{rand.Next(0, 100)}";
                                }

                                v.Timestamp = DateTime.UtcNow;
                                v.StatusCode = StatusCodes.Good;
                                v.ClearChangeMasks(SystemContext, false);
                            }
                            catch { }
                        }
                    }
                    await Task.Delay(1000);
                }
            });
        }

        private FolderState CreateFolder(NodeState? parent, string browseName, string displayName, IDictionary<NodeId, IList<IReference>>? externalReferences)
        {
            var folder = new FolderState(parent)
            {
                SymbolicName = browseName,
                ReferenceTypeId = ReferenceTypeIds.Organizes,
                TypeDefinitionId = ObjectTypeIds.FolderType,
                NodeId = new NodeId(browseName, NamespaceIndex),
                BrowseName = new QualifiedName(browseName, NamespaceIndex),
                DisplayName = new LocalizedText(displayName)
            };

            if (parent != null) parent.AddChild(folder);
            else if (externalReferences != null)
            {
                if (!externalReferences.TryGetValue(ObjectIds.ObjectsFolder, out var refs))
                    externalReferences[ObjectIds.ObjectsFolder] = refs = new List<IReference>();
                refs.Add(new NodeStateReference(ReferenceTypeIds.Organizes, false, folder.NodeId));
            }

            return folder;
        }

        private static string SanitizeBrowseName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Item";
            var invalid = Path.GetInvalidFileNameChars().Concat(new[] { ' ', '/', '\\', ':' }).ToArray();
            var cleaned = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
            if (string.IsNullOrEmpty(cleaned)) return "Item";
            return cleaned.Length > 64 ? cleaned.Substring(0, 64) : cleaned;
        }

        // -------------------------
        // Dynamic create/delete API
        // -------------------------

        // Create a new variable node under a given folder browseName (e.g. "MTP_Equipment" or any folder browseName).
        // parentFolderBrowseName: the folder's NodeId (browseName) or name; fallback to root "MTP_Equipment".
        public NodeId CreateVariableNode(string parentFolderBrowseName, string browseName, string displayName, NodeId dataType, object initialValue)
        {
            lock (_lock)
            {
                try
                {
                    // Find parent folder by NodeId browseName, falling back to MTP_Equipment root
                    FolderState? parent = FindPredefinedNode(new NodeId(parentFolderBrowseName, NamespaceIndex), typeof(FolderState)) as FolderState;
                    if (parent == null)
                    {
                        parent = FindPredefinedNode(new NodeId("MTP_Equipment", NamespaceIndex), typeof(FolderState)) as FolderState;
                        if (parent == null)
                            throw new InvalidOperationException("Parent folder not found and MTP_Equipment root not present.");
                    }

                    // Ensure browseName sanitized and unique NodeId
                    var safeBrowse = SanitizeBrowseName(browseName);
                    var baseNodeIdStr = $"{parentFolderBrowseName}::{safeBrowse}";
                    var nodeId = new NodeId(baseNodeIdStr, NamespaceIndex);
                    int suffix = 1;
                    while (FindPredefinedNode(nodeId, typeof(NodeState)) != null)
                    {
                        nodeId = new NodeId(baseNodeIdStr + $"_{suffix}", NamespaceIndex);
                        suffix++;
                    }

                    var variable = new BaseDataVariableState(parent)
                    {
                        NodeId = nodeId,
                        BrowseName = new QualifiedName(safeBrowse, NamespaceIndex),
                        DisplayName = new LocalizedText(displayName ?? safeBrowse),
                        TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
                        DataType = dataType,
                        ValueRank = ValueRanks.Scalar,
                        AccessLevel = AccessLevels.CurrentReadOrWrite,
                        UserAccessLevel = AccessLevels.CurrentReadOrWrite,
                        Value = initialValue,
                        StatusCode = StatusCodes.Good,
                        Timestamp = DateTime.UtcNow
                    };

                    // write handler to accept typed writes (similar to existing behaviour)
                    variable.OnSimpleWriteValue = (ISystemContext context, NodeState node, ref object value) =>
                    {
                        lock (_lock)
                        {
                            try
                            {
                                // Basic type enforcement: only accept values with matching CLR types for the chosen DataType.
                                bool ok = false;
                                if (dataType == DataTypeIds.Int32 && value is int) ok = true;
                                else if (dataType == DataTypeIds.Byte && value is byte) ok = true;
                                else if (dataType == DataTypeIds.Boolean && value is bool) ok = true;
                                else if (dataType == DataTypeIds.Double && value is double) ok = true;
                                else if (dataType == DataTypeIds.String && value is string) ok = true;
                                // fallback: accept and attempt conversion for primitives
                                if (!ok)
                                {
                                    try
                                    {
                                        if (dataType == DataTypeIds.Int32) value = Convert.ToInt32(value);
                                        else if (dataType == DataTypeIds.Double) value = Convert.ToDouble(value);
                                        else if (dataType == DataTypeIds.Boolean) value = Convert.ToBoolean(value);
                                        else if (dataType == DataTypeIds.Byte) value = Convert.ToByte(value);
                                        else if (dataType == DataTypeIds.String) value = Convert.ToString(value);
                                        ok = true;
                                    }
                                    catch { ok = false; }
                                }

                                if (ok)
                                {
                                    variable.Value = value;
                                    variable.Timestamp = DateTime.UtcNow;
                                    variable.StatusCode = StatusCodes.Good;
                                    variable.ClearChangeMasks(SystemContext, false);
                                    _userWritten.Add(variable);
                                    Console.WriteLine($"[CREATE-WRITE] {variable.DisplayName} updated to {variable.Value}");
                                }
                                else
                                {
                                    Console.WriteLine($"[WARN] Write rejected due to type mismatch for {variable.DisplayName}");
                                }
                            }
                            catch { }
                        }
                        return ServiceResult.Good;
                    };

                    parent.AddChild(variable);
                    AddPredefinedNode(SystemContext, variable);
                    _variables.Add(variable);

                    Console.WriteLine($"[INFO] Created variable node {variable.NodeId} ({variable.DisplayName}) under {parent.NodeId}");
                    return variable.NodeId;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ERROR] CreateVariableNode failed: {ex}");
                    throw;
                }
            }
        }

        // Delete a node by its NodeId.
        // Returns true if deleted.
        public bool DeleteNode(NodeId nodeId)
        {
            lock (_lock)
            {
                try
                {
                    // Try direct find first
                    var node = FindPredefinedNode(nodeId, typeof(NodeState)) as NodeState;

                    // If not found, try only the identifier string (no namespace)
                    if (node == null && nodeId?.Identifier != null)
                    {
                        node = FindPredefinedNode(new NodeId(nodeId.Identifier!.ToString()), typeof(NodeState)) as NodeState;
                    }

                    if (node == null)
                    {
                        Console.WriteLine($"[WARN] DeleteNode: node {nodeId} not found.");
                        return false;
                    }

                    // If it's a variable, remove from variables collection
                    if (node is BaseDataVariableState variable)
                    {
                        _variables.Remove(variable);
                    }

                    // If node is a folder and known in _equipmentFolders, remove mapping
                    if (node is FolderState folder)
                    {
                        var pair = _equipmentFolders.FirstOrDefault(kv => kv.Value == folder);
                        if (!string.IsNullOrEmpty(pair.Key))
                        {
                            _equipmentFolders.Remove(pair.Key);
                        }

                        // Clean up any variables that have this folder as Parent
                        var toRemove = _variables.Where(v => object.ReferenceEquals(v.Parent, folder)).ToList();
                        foreach (var rem in toRemove)
                        {
                            _variables.Remove(rem);
                        }
                    }

                    // Remove from address space (supply required List<LocalReference>)
                    RemovePredefinedNode(SystemContext, node, new List<LocalReference>());
                    Console.WriteLine($"[INFO] Deleted node {nodeId}");
                    return true;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ERROR] DeleteNode failed: {ex}");
                    return false;
                }
            }
        }

        // Utility to print known variable nodes to console
        public void PrintKnownNodes()
        {
            lock (_lock)
            {
                Console.WriteLine("[KNOWN NODES]");
                foreach (var v in _variables)
                {
                    Console.WriteLine($" - NodeId: {v.NodeId}  DisplayName: {v.DisplayName}  DataType: {v.DataType}  Value: {v.Value}");
                }
            }
        }
    }
}
