using ICTC.WifiConnect;
int tests=0;
void Check(bool v){if(!v)throw new Exception("Test failed");tests++;}
void Reject(string s,string p){try{Protocol.Encode(s,p);throw new Exception("Expected invalid");}catch(ArgumentException){tests++;}}
Check(Convert.ToHexString(Protocol.Encode("ICTC Test","12345&<>!?"))=="494357430101090A4943544320546573743132333435263C3E213F");
Check(Protocol.WifiQrPayload("ICTC Test","12345&<>!?")=="WIFI:T:WPA;S:ICTC Test;P:12345&<>!?;;");
Check(Protocol.WifiQrPayload("a\\b;c\"d",",e:f;x\\1z")=="WIFI:T:WPA;S:a\\\\b\\;c\\\"d;P:\\,e\\:f\\;x\\\\1z;;");
Check(Protocol.Encode("Đất Thủ","abcdefgh")[6]==12);
Check(Protocol.Encode(new string('a',32),new string('x',63)).Length==103);
var round=Protocol.Decode(Protocol.Encode("Đất Thủ","abcdefgh"));Check(round.Ssid=="Đất Thủ"&&round.Pass=="abcdefgh");
Check(Protocol.Decode(Protocol.Encode("ICTC Test","12345&<>!?")).Ssid=="ICTC Test");
foreach(byte[] bad in new[]{new byte[0],new byte[]{73,67,87,67,1,1,1,8},new byte[]{73,67,87,67,2,1,1,8}}){try{Protocol.Decode(bad);throw new Exception();}catch(ArgumentException){tests++;}}
Check(Protocol.Ack(2).Length==6&&Protocol.Ack(2)[5]==2);
Reject("","abcdefgh");Reject(new string('a',33),"abcdefgh");Reject("a","1234567");Reject("a",new string('x',64));Reject("a\n","abcdefgh");Reject("a","abcd\n123");
try{Protocol.WifiQrPayload("","abcdefgh");throw new Exception();}catch(ArgumentException){tests++;}
try{Protocol.WifiQrPayload("a","1234567");throw new Exception();}catch(ArgumentException){tests++;}
for(byte n=0;n<4;n++)Check(Protocol.ReadStatus(new byte[]{73,67,87,67,1,n})==n);
foreach(byte[] a in new[]{new byte[0],new byte[]{73,67,87,67,1,9}}){try{Protocol.ReadStatus(a);throw new Exception();}catch(IOException){tests++;}}
// WifiAdvisorLogic unit tests
string sampleNetsh = """
SSID 1 : VNPT_Home
    BSSID 1                 : aa:bb:cc:dd:ee:01
         Signal             : 82%
         Radio type         : 802.11n
         Channel            : 6
    BSSID 2                 : aa:bb:cc:dd:ee:02
         Signal             : 64%
         Radio type         : 802.11ac
         Channel            : 36
SSID 2 : Neighbor_1
    BSSID 1                 : 11:22:33:44:55:01
         Signal             : 70%
         Radio type         : 802.11n
         Channel            : 6
SSID 3 : Neighbor_2
    BSSID 1                 : 11:22:33:44:55:02
         Signal             : 68%
         Radio type         : 802.11n
         Channel            : 6
""";
var parsed=WifiAdvisorLogic.ParseNetshBssids(sampleNetsh);
Check(parsed.Count==4);
Check(parsed[0].Ssid=="VNPT_Home"&&parsed[0].Channel==6&&parsed[0].Band=="2.4 GHz");
Check(parsed[1].Channel==36&&parsed[1].Band=="5 GHz");
var rec24=WifiAdvisorLogic.RecommendChannel(parsed,"2.4 GHz",6);
Check(rec24.SameChannelCount==3&&(rec24.RecommendedChannel==1||rec24.RecommendedChannel==11));
var rec5=WifiAdvisorLogic.RecommendChannel(parsed,"5 GHz",36);
Check(rec5.SameChannelCount==1&&rec5.RecommendedChannel!=36);
var latGood=WifiAdvisorLogic.ComputeLatencyStats(10,new long[]{2,3,2,3,2,3,2,3,2,3});
Check(latGood.LossRate==0&&latGood.JitterMs==1.0&&latGood.QualityLabel.Contains("Tốt"));
var latBad=WifiAdvisorLogic.ComputeLatencyStats(10,new long[]{5,45,8,60,12,70});
Check(latBad.LossRate>=0.39&&latBad.JitterMs>=30&&latBad.QualityLabel.Contains("Kém"));
var secGood=WifiAdvisorLogic.EvaluateSecurity(true,"WPA2-Personal","Public",true,true,true);
Check(secGood.PassedCount==5&&secGood.TotalCount==5);
var secBad=WifiAdvisorLogic.EvaluateSecurity(true,"Mở","Private",false,false,false);
Check(secBad.PassedCount==0);
Check(WifiAdvisorLogic.IsSafeInterfaceAlias("Wi-Fi"));
Check(!WifiAdvisorLogic.IsSafeInterfaceAlias("Wi-Fi'; calc.exe"));
Check(WifiAdvisorLogic.IsKnownSecureDns(new[]{"1.1.1.1"}));
Check(!WifiAdvisorLogic.IsKnownSecureDns(new[]{"192.168.1.1"}));
var diag=WifiAdvisorLogic.BuildRootCauseDiagnosis("VNPT_Home",42,"2.4 GHz",6,72,latBad,rec24);
Check(diag.Findings.Count>=4&&diag.RouterChecklist.Count==5);
Check(WifiAdvisorLogic.ClampProfilePosition(-3,5)==0&&WifiAdvisorLogic.ClampProfilePosition(9,5)==4);
var profiles=new[]{"Home_5G","Home_24G","Cafe_WiFi"};
var visible=new[]{("Home_24G",88),("Home_5G",54),("Unknown_Net",99)};
var byPriority=WifiAdvisorLogic.PickBestReconnectProfile(profiles,visible,preferStrongest:false);
Check(byPriority is not null&&byPriority.ProfileName=="Home_5G");
var byStrongest=WifiAdvisorLogic.PickBestReconnectProfile(profiles,visible,preferStrongest:true);
Check(byStrongest is not null&&byStrongest.ProfileName=="Home_24G"&&byStrongest.SignalPercent==88);
// 0.4.0 Pro advanced algorithm tests
Check(rec24.Scores is not null&&rec24.Scores.Count==3);
var dualIsp=WifiAdvisorLogic.AnalyzeDualHop(latGood,latBad);
Check(dualIsp.Contains("ISP")||dualIsp.Contains("nhà mạng"));
var sm=new AutoHealStateMachine();
var cand=new ReconnectCandidate("Home_5G",85);
Check(!sm.EvaluateSample(true,false,35,cand,"Home_24G").ShouldSwitch);
Check(!sm.EvaluateSample(true,false,35,cand,"Home_24G").ShouldSwitch);
Check(sm.EvaluateSample(true,false,35,cand,"Home_24G").ShouldSwitch);
sm.RecordOutcome(false);Check(sm.CurrentBackoffSeconds==60);
sm.RecordOutcome(true);Check(sm.CurrentBackoffSeconds==30);
var dnsRanked=WifiAdvisorLogic.RankDnsResults(new[]{
    new DnsRaceResult("A","1.1.1.1","1.0.0.1","",28,45,true),
    new DnsRaceResult("B","8.8.8.8","8.8.4.4","",12,18,true),
    new DnsRaceResult("C","9.9.9.9","149.112.112.112","",9999,9999,false)
});
Check(dnsRanked[0].Provider=="B"&&dnsRanked[2].Provider=="C");
string sampleArp="""
  192.168.1.1           aa-bb-cc-dd-ee-01     dynamic
  192.168.1.50          aa-bb-cc-dd-ee-01     dynamic
""";
var arpEntries=WifiAdvisorLogic.ParseArpTable(sampleArp);
Check(arpEntries.Count==2&&WifiAdvisorLogic.DetectArpSpoofing(arpEntries,"192.168.1.1").HasThreat);
Check(WifiAdvisorLogic.DetectEvilTwin("VNPT_Home","WPA2-Personal",new[]{("VNPT_Home","Mở",90)}).HasThreat);
Check(!WifiAdvisorLogic.DetectEvilTwin("VNPT_Home","WPA2-Personal",new[]{("VNPT_Home","WPA2-Personal",90)}).HasThreat);
// AES-256-GCM Encrypted Vault tests
var vaultItems=new List<VaultEntry>{new("VNPT_Home","SecretPass#123","Nhà",DateTime.UtcNow)};
byte[] enc=WifiVault.Encrypt(vaultItems,"MasterPass#2026");
var dec=WifiVault.Decrypt(enc,"MasterPass#2026");
Check(dec.Count==1&&dec[0].Ssid=="VNPT_Home"&&dec[0].Password=="SecretPass#123");
try{WifiVault.Decrypt(enc,"WrongPass123");throw new Exception("Should fail");}catch(UnauthorizedAccessException){tests++;}
enc[^1]^=0xFF;
try{WifiVault.Decrypt(enc,"MasterPass#2026");throw new Exception("Should detect tamper");}catch(UnauthorizedAccessException){tests++;}
// 0.5.0 Pro tests: OUI vendor lookup, room quality rating, report export
Check(WifiAdvisorLogic.LookupOuiVendor("a0:65:18:11:22:33")=="VNPT Tech");
Check(WifiAdvisorLogic.LookupOuiVendor("02:ab:cd:ef:11:22").Contains("MAC ngẫu nhiên"));
Check(WifiAdvisorLogic.RateRoomQuality(80,4,1.2)=="Tuyệt vời");
Check(WifiAdvisorLogic.RateRoomQuality(30,40,18).Contains("Yếu"));
string md=WifiAdvisorLogic.BuildDiagnosticReportMarkdown("VNPT_Home","192.168.1.1","5 GHz",36,82,866,"OK",new[]{"Ổn định"},new[]{new LanDevice("192.168.1.1","a0:65:18:00:00:01","VNPT Tech","router","Modem / Router")},new[]{new RoomMeasurement("Phòng khách","5 GHz",36,82,866,3,1.0,"Tuyệt vời")});
Check(md.Contains("0.5.0 Pro")&&md.Contains("Phòng khách")&&md.Contains("VNPT Tech"));
// 0.7.0 Pro Active Defense tests: exposed port audit, trusted LAN intruder detection, password entropy
var ports=WifiDefenseLogic.AuditExposedPorts(new[]{("127.0.0.1",445),("0.0.0.0",445),("0.0.0.0",3389),("0.0.0.0",8080)});
Check(ports.Count==2&&ports[0].Port==445&&ports[1].Port==3389);
var lanRaw=new[]{
    new LanDevice("192.168.1.1","a0:65:18:00:00:01","VNPT Tech","gw","Modem / Router"),
    new LanDevice("192.168.1.10","aa:bb:cc:dd:ee:01","Apple","iphone","Thiết bị LAN"),
    new LanDevice("192.168.1.99","de:ad:be:ef:00:99","Thiết bị mạng","unknown","Thiết bị LAN")
};
var lanTagged=WifiDefenseLogic.TagTrustedDevices(lanRaw,new HashSet<string>{"aa:bb:cc:dd:ee:01"});
Check(lanTagged[0].Role.Contains("THIẾT BỊ LẠ")&&lanTagged.Any(d=>d.Role=="Tin cậy"));
Check(WifiDefenseLogic.EvaluatePasswordStrength("12345678").Score<=2);
Check(WifiDefenseLogic.EvaluatePasswordStrength("0912345678").Score<=2);
Check(WifiDefenseLogic.EvaluatePasswordStrength("K9#mP2!vX8@qL5zR").Score==5);
// 0.8.0 Pro Commercial tests: IDW 2D Heatmap, Smart Network Context, ECDSA P-256 License
var pins=new List<HeatmapPin>{new("A",0.0,0.0,90,2,"5 GHz",36),new("B",1.0,0.0,30,25,"2.4 GHz",6)};
Check(Math.Abs(WifiCommercialLogic.InterpolateSignalIdw(pins,0.0,0.0)-90)<0.1);
Check(Math.Abs(WifiCommercialLogic.InterpolateSignalIdw(pins,0.5,0.0)-60)<0.1);
var trustedNets=new List<TrustedNetworkFingerprint>{new("VNPT_Home","a0:65:18:00:00:01","Nhà")};
Check(WifiCommercialLogic.ClassifyNetworkContext("VNPT_Home","a0:65:18:00:00:01",trustedNets).ZoneType=="Trusted");
Check(WifiCommercialLogic.ClassifyNetworkContext("VNPT_Home","de:ad:be:ef:00:00",trustedNets).ZoneType=="Suspect");
Check(WifiCommercialLogic.ClassifyNetworkContext("Cafe_Free","11:22:33:44:55:66",trustedNets).ZoneType=="Public");
using (var ecdsa=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
{
    byte[] priv=ecdsa.ExportPkcs8PrivateKey();
    byte[] pub=ecdsa.ExportSubjectPublicKeyInfo();
    string key=WifiCommercialLogic.SignLicenseKey("PRO","Nguyen Minh Huy",new DateTime(2028,12,31),priv);
    var okLic=WifiCommercialLogic.VerifyLicenseKey(key,pub,new DateTime(2026,12,22));
    Check(okLic.IsValid&&okLic.Tier=="PRO"&&okLic.Owner=="Nguyen Minh Huy");
    var expLic=WifiCommercialLogic.VerifyLicenseKey(key,pub,new DateTime(2029,1,1));
    Check(!expLic.IsValid&&expLic.Tier=="EXPIRED");
    var badLic=WifiCommercialLogic.VerifyLicenseKey(key+"X",pub,new DateTime(2026,12,22));
    Check(!badLic.IsValid);
}
// 0.9.0 Pro Power Suite tests: Hosts Blocker, Netstat Stream, Bitrate, LAN Aliases
Check(WifiPowerLogic.IsValidDomain("tiktok.com")&&!WifiPowerLogic.IsValidDomain("bad domain;rm"));
string origHosts="127.0.0.1 localhost\n";
string blockedHosts=WifiPowerLogic.BuildUpdatedHostsContent(origHosts,new[]{"https://www.tiktok.com/abc","facebook.com"});
Check(blockedHosts.Contains("127.0.0.1 localhost")&&blockedHosts.Contains("0.0.0.0 tiktok.com")&&blockedHosts.Contains("0.0.0.0 www.facebook.com"));
string clearedHosts=WifiPowerLogic.BuildUpdatedHostsContent(blockedHosts,Array.Empty<string>());
Check(clearedHosts.Contains("127.0.0.1 localhost")&&!clearedHosts.Contains("tiktok.com"));
string sampleNetstat="""
  TCP    192.168.1.5:51234      142.250.190.46:443     ESTABLISHED     1234
  TCP    0.0.0.0:445            0.0.0.0:0              LISTENING       4
""";
var flows=WifiPowerLogic.ParseNetstatOutput(sampleNetstat,new Dictionary<int,string>{[1234]="chrome"},"chrome");
Check(flows.Count==1&&flows[0].ProcessName=="chrome"&&flows[0].RemoteEndpoint=="142.250.190.46:443");
Check(WifiPowerLogic.FormatBitrate(250_000)=="2 Mbps");
var aliased=WifiPowerLogic.ApplyLanAliases(lanRaw,new Dictionary<string,string>{["aa:bb:cc:dd:ee:01"]="iPhone anh Huy"});
Check(aliased.Any(d=>d.Hostname=="iPhone anh Huy"));
// 1.0.0 Pro Principal Audit tests: 6 GHz RF CCI+ACI, Multi-locale netsh, SNR+MOS, OUI Rogue AP, PS Escaping
string multiLocaleNetsh="""
SSID 1 : Office_6G
    BSSID 1                 : a0:65:18:11:22:33
         Signal             : 78%
         Radio type         : 802.11ax
         Band               : 6 GHz
         Kanal              : 37
SSID 2 : Office_6G
    BSSID 1                 : 24:0a:c4:99:88:77
         Signal             : 85%
         Radio type         : 802.11ax
         Band               : 6 GHz
         チャネル           : 37
""";
var parsed6=WifiAdvisorLogic.ParseNetshBssids(multiLocaleNetsh);
Check(parsed6.Count==2&&parsed6[0].Band=="6 GHz"&&parsed6[0].Channel==37&&parsed6[1].Channel==37);
var rec6=WifiAdvisorLogic.RecommendChannel(parsed6,"6 GHz",37,channelWidthMhz:80);
Check(rec6.RecommendedChannel!=37&&rec6.Scores is not null&&rec6.Scores.Count>=10);
var linkGood=WifiAdvisorLogic.ComputeLinkQuality(85,Array.Empty<BssidChannelInfo>(),36,"5 GHz",latGood);
var linkBad=WifiAdvisorLogic.ComputeLinkQuality(25,parsed,"6"=="6"?6:6,"2.4 GHz",latBad);
Check(linkGood.MosScore>=4.0&&linkGood.SnrDb>=35&&linkBad.MosScore<linkGood.MosScore);
var rogueOui=WifiAdvisorLogic.DetectEvilTwin("Office_6G","WPA2-Personal",new[]{("Office_6G","WPA2-Personal",85)},parsed6);
Check(rogueOui.HasThreat&&rogueOui.Title.Contains("Rogue AP"));
Check(WifiAdvisorLogic.EscapePowerShellSingleQuote("C:\\Users\\O'Connor\\hosts")=="C:\\Users\\O''Connor\\hosts");
// 1.1.0 Pro Auto-Updater tests: SemVer, SHA-512 Base64, Manifest JSON
Check(AppUpdaterLogic.IsNewerVersion("1.1.0","1.2.0")&&!AppUpdaterLogic.IsNewerVersion("1.1.0","1.1.0")&&!AppUpdaterLogic.IsNewerVersion("1.2.0","1.1.9"));
byte[] samplePayload=System.Text.Encoding.UTF8.GetBytes("ICTC-Installer-Payload");
string sha512=AppUpdaterLogic.ComputeSha512Base64(samplePayload);
Check(AppUpdaterLogic.VerifySha512Base64(samplePayload,sha512)&&!AppUpdaterLogic.VerifySha512Base64(samplePayload,"invalid=="));
string sampleManifest=$$"""{"version":"1.2.0","fileName":"Setup.exe","downloadUrl":"https://github.com/kuzinhy/ictc-wifi-connect/releases/download/v1.2.0/Setup.exe","sha512":"{{sha512}}","size":22}""";
var parsedManifest=AppUpdaterLogic.ParseManifestJson(sampleManifest);
Check(parsedManifest is not null&&parsedManifest.Version=="1.2.0");
Check(AppUpdaterLogic.ParseManifestJson("""{"version":"1.2.0","downloadUrl":"http://insecure.example/x.exe","sha512":"abc"}""") is null);
// 2.0.0 Pro (.NET 10 LTS) tests: Frequency kHz -> Channel/Band & 802.11 IE TLV decoder (Width + WPS)
var f24=WifiAdvisorLogic.ChannelFromFrequencyKhz(2437000);Check(f24.Channel==6&&f24.Band=="2.4 GHz");
var f5=WifiAdvisorLogic.ChannelFromFrequencyKhz(5180000);Check(f5.Channel==36&&f5.Band=="5 GHz");
var f6=WifiAdvisorLogic.ChannelFromFrequencyKhz(6135000);Check(f6.Channel==37&&f6.Band=="6 GHz");
// IE blob: HT Op (id=61,len=2,sec=1 -> 40MHz) + VHT Op (id=192,len=3,width=1 -> 80MHz) + WPS Vendor IE (id=221,len=4,00-50-F2-04)
byte[] sampleIe=new byte[]{61,2,36,1, 192,3,1,42,0, 221,4,0x00,0x50,0xF2,0x04};
var ie=WifiAdvisorLogic.ParseBeaconInformationElements(sampleIe);
Check(ie.ChannelWidthMhz==80&&ie.WpsEnabled);
byte[] cleanIe=new byte[]{192,3,2,50,0}; // 160 MHz, no WPS
var ie160=WifiAdvisorLogic.ParseBeaconInformationElements(cleanIe);
Check(ie160.ChannelWidthMhz==160&&!ie160.WpsEnabled);
Console.WriteLine($"PASS: {tests} .NET 10 (2.0.0 PRO) full wireless, IE/WPS, defense & auto-updater checks.");
