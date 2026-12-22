package vn.ictc.wificonnect;
import android.Manifest;
import android.annotation.SuppressLint;
import android.app.Activity;
import android.bluetooth.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.ConnectivityManager;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.wifi.ScanResult;
import android.net.wifi.WifiInfo;
import android.net.wifi.WifiManager;
import android.net.wifi.WifiNetworkSuggestion;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.widget.*;
import com.google.zxing.BarcodeFormat;
import com.google.zxing.common.BitMatrix;
import com.google.zxing.qrcode.QRCodeWriter;
import java.util.*;

public final class MainActivity extends Activity {
 private final List<BluetoothDevice> devices=new ArrayList<>();
 private final List<WifiNetworkSuggestion> currentSuggestions=new ArrayList<>();
 private Spinner picker; private TextView status,statusPill; private Button start,stop; private ListView suggestionList; private ImageView qrView; private Spinner pcPicker; private EditText inSsid,inPass; private TextView speedInfo,securityInfo; private android.content.SharedPreferences prefs;
 private final android.content.SharedPreferences.OnSharedPreferenceChangeListener listener=(p,k)->runOnUiThread(this::update);
 int dp(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
 TextView text(String t,int size,int color,boolean bold){TextView v=new TextView(this);v.setText(t);v.setTextSize(size);v.setTextColor(color);if(bold)v.setTypeface(null,Typeface.BOLD);return v;}
 GradientDrawable bg(int color,int radius){GradientDrawable g=new GradientDrawable();g.setColor(color);g.setCornerRadius(dp(radius));return g;}
 TextView pill(String t){TextView v=text(t,12,0xff066a6d,true);v.setBackground(bg(0xffe6f4f4,99));v.setPadding(dp(16),dp(7),dp(16),dp(7));return v;}
 Button button(String label,int color){Button b=new Button(this);b.setText(label);b.setAllCaps(false);b.setTextColor(Color.WHITE);b.setBackgroundTintList(android.content.res.ColorStateList.valueOf(color));b.setMinHeight(dp(48));return b;}
 void add(LinearLayout l,View v,int margin){LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-1,-2);p.bottomMargin=dp(margin);l.addView(v,p);}
 void addWrap(LinearLayout l,View v,int margin){LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-2,-2);p.bottomMargin=dp(margin);l.addView(v,p);}
 LinearLayout card(LinearLayout root){LinearLayout c=new LinearLayout(this);c.setOrientation(LinearLayout.VERTICAL);c.setPadding(dp(18),dp(18),dp(18),dp(18));GradientDrawable g=bg(Color.WHITE,16);g.setStroke(dp(1),0xffdfe7ee);c.setBackground(g);add(root,c,16);return c;}
 @Override public void onCreate(Bundle state){
  super.onCreate(state);prefs=getSharedPreferences("receiver_state",MODE_PRIVATE);
  ScrollView sc=new ScrollView(this);sc.setFillViewport(true);
  LinearLayout root=new LinearLayout(this);root.setOrientation(LinearLayout.VERTICAL);root.setPadding(dp(18),dp(20),dp(18),dp(20));root.setBackgroundColor(Color.rgb(238,242,246));
  sc.addView(root);setContentView(sc);
  sc.setOnApplyWindowInsetsListener((view,insets)->{android.graphics.Insets bars=insets.getInsets(WindowInsets.Type.systemBars());view.setPadding(bars.left,bars.top,bars.right,bars.bottom);return insets;});
  LinearLayout hero=new LinearLayout(this);hero.setOrientation(LinearLayout.VERTICAL);hero.setPadding(dp(20),dp(22),dp(20),dp(22));hero.setBackground(bg(0xff0d3144,18));
  add(hero,text("ICTC WIFI CONNECT",24,Color.WHITE,true),8);
  add(hero,text("Nhận Wi-Fi từ máy tính đã ghép nối",15,0xffc4edee,false),12);
  statusPill=pill("Đang kiểm tra…");addWrap(hero,statusPill,0);add(root,hero,16);
  LinearLayout c=card(root);
  add(c,text("Máy tính được phép gửi",18,0xff192d40,true),8);
  add(c,text("Ghép nối Windows với điện thoại trong Cài đặt Bluetooth. Chỉ máy được chọn có thể gửi Wi-Fi.",14,0xff64788a,false),14);
  picker=new Spinner(this);add(c,picker,12);
  Button pair=button("Mở Cài đặt Bluetooth",0xff46687a);pair.setOnClickListener(v->startActivity(new Intent(Settings.ACTION_BLUETOOTH_SETTINGS)));add(c,pair,6);
  Button reload=button("Làm mới danh sách",0xff46687a);reload.setOnClickListener(v->ensurePermission());add(c,reload,0);
  LinearLayout stateCard=card(root);
  add(stateCard,text("Chế độ nhận",18,0xff192d40,true),8);
  status=text("Đang kiểm tra…",15,0xff192d40,false);add(stateCard,status,12);
  start=button("Bật nhận Wi-Fi",0xff087F83);start.setOnClickListener(v->begin());add(stateCard,start,6);
  stop=button("Dừng nhận",0xff46687a);stop.setOnClickListener(v->{stopService(new Intent(this,ReceiverService.class));});add(stateCard,stop,0);
  LinearLayout rev=card(root);
  add(rev,text("Gửi Wi-Fi từ điện thoại về Windows",18,0xff192d40,true),8);
  add(rev,text("Bật \"Nhận từ điện thoại\" trong ứng dụng Windows trước, rồi điền SSID và mật khẩu ở đây. Chỉ máy đã ghép nối mới nhận được.",14,0xff64788a,false),12);
  pcPicker=new Spinner(this);add(rev,pcPicker,10);
  inSsid=new EditText(this);inSsid.setHint("Tên mạng (SSID)");inSsid.setTextSize(15);add(rev,inSsid,8);
  inPass=new EditText(this);inPass.setHint("Mật khẩu WPA2 (8–63 ký tự ASCII)");inPass.setTextSize(15);
  inPass.setInputType(android.text.InputType.TYPE_CLASS_TEXT|android.text.InputType.TYPE_TEXT_VARIATION_PASSWORD);add(rev,inPass,12);
  Button send=button("Gửi Wi-Fi về máy tính",0xff087F83);send.setOnClickListener(v->sendReverse());add(rev,send,0);
  LinearLayout spd=card(root);
  add(spd,text("Tốc độ & Chẩn đoán Wi-Fi",18,0xff192d40,true),8);
  add(spd,text("Hiển thị tốc độ kết nối, băng tần (2.4/5 GHz), kênh sóng, chuẩn Wi-Fi và mức sóng hiện tại. Hoàn toàn cục bộ, không gửi dữ liệu ra ngoài.",14,0xff64788a,false),12);
  speedInfo=text("Đang đọc…",15,0xff192d40,false);add(spd,speedInfo,10);
  Button speedReload=button("Chẩn đoán lại Wi-Fi",0xff46687a);speedReload.setOnClickListener(v->update());add(spd,speedReload,0);
  LinearLayout sec=card(root);
  add(sec,text("Bảo mật Wi-Fi công cộng",18,0xff192d40,true),8);
  add(sec,text("Kiểm tra chuẩn mã hóa Wi-Fi, DNS riêng tư (Private DNS/DoT) và VPN khi dùng Wi-Fi quán cafe, sân bay, khách sạn.",14,0xff64788a,false),12);
  securityInfo=text("Đang kiểm tra bảo mật…",15,0xff192d40,false);add(sec,securityInfo,12);
  Button dnsBtn=button("Mở Cài đặt Mạng & DNS riêng tư",0xff087F83);dnsBtn.setOnClickListener(v->openSettingsSafe(Settings.ACTION_WIRELESS_SETTINGS));add(sec,dnsBtn,6);
  Button vpnBtn=button("Mở Cài đặt VPN",0xff46687a);vpnBtn.setOnClickListener(v->openSettingsSafe(Settings.ACTION_VPN_SETTINGS));add(sec,vpnBtn,0);
  LinearLayout help=card(root);
  add(help,text("Cách hoạt động",18,0xff192d40,true),8);
  add(help,text("1. Chọn máy tin cậy và bật nhận.\n2. Nhập SSID và mật khẩu trên Windows.\n3. Nếu Android yêu cầu, cho phép ứng dụng đề xuất mạng.\n4. Android sẽ quyết định thời điểm kết nối.",15,0xff42576a,false),10);
  Button wifi=button("Mở Cài đặt Wi-Fi",0xff46687a); wifi.setOnClickListener(v->startActivity(new Intent(Settings.ACTION_WIFI_SETTINGS)));add(help,wifi,0);
  LinearLayout sug=card(root);
  add(sug,text("Mạng ICTC đã đề xuất",18,0xff192d40,true),8);
  add(sug,text("Danh sách mạng ứng dụng đã đề xuất cho Android. Gỡ khi không còn dùng.",14,0xff64788a,false),12);
  suggestionList=new ListView(this);suggestionList.setDividerHeight(0);
  LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,dp(150));lp.bottomMargin=dp(12);sug.addView(suggestionList,lp);
  Button remove=button("Gỡ đề xuất đã chọn",0xff46687a);remove.setOnClickListener(v->removeSelected());add(sug,remove,6);
  Button clearAll=button("Gỡ tất cả đề xuất",0xff46687a);clearAll.setOnClickListener(v->removeAll());add(sug,clearAll,0);
  LinearLayout qrCard=card(root);
  add(qrCard,text("Mã QR chia sẻ Wi-Fi",18,0xff192d40,true),8);
  add(qrCard,text("Hiện mã của cấu hình mới nhận trong phiên nhận này. Xóa mã khi chia sẻ xong.",14,0xff64788a,false),12);
  qrView=new ImageView(this);add(qrCard,qrView,12);
  Button qrClear=button("Xóa mã QR đang hiển thị",0xff46687a);qrClear.setOnClickListener(v->{Protocol.lastQrPayload=null;update();});add(qrCard,qrClear,0);
  add(root,text("WPA2-Personal · Bluetooth xác thực và mã hóa · Không lưu mật khẩu tại ứng dụng.",12,0xff64788a,false),6);
  ensurePermission();
 }
 @Override protected void onResume(){super.onResume();if(prefs!=null)prefs.registerOnSharedPreferenceChangeListener(listener);if(hasBluetooth())reload();update();}
 @Override protected void onPause(){if(prefs!=null)prefs.unregisterOnSharedPreferenceChangeListener(listener);super.onPause();}
 boolean hasBluetooth(){return Build.VERSION.SDK_INT<31||checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT)==PackageManager.PERMISSION_GRANTED;}
 void ensurePermission(){
  if(!hasBluetooth()){requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT},10);return;}
  reload();
 }
 @Override public void onRequestPermissionsResult(int r,String[] p,int[] grant){super.onRequestPermissionsResult(r,p,grant);if(r==10){if(hasBluetooth())reload();else status.setText("Cần quyền Thiết bị ở gần để nhận qua Bluetooth.");}}
 @SuppressLint("MissingPermission")
 void reload(){
  if(picker==null||!hasBluetooth())return;
  try{
   BluetoothManager manager=(BluetoothManager)getSystemService(BLUETOOTH_SERVICE);
   BluetoothAdapter adapter=manager.getAdapter();
   devices.clear();
   if(adapter!=null&&adapter.isEnabled())devices.addAll(adapter.getBondedDevices());
   devices.sort(Comparator.comparing(x->String.valueOf(x.getName())));
   List<String> names=new ArrayList<>();for(BluetoothDevice d:devices)names.add(d.getName()+" ("+d.getAddress()+")");
   if(names.isEmpty())names.add("Chưa có thiết bị ghép nối");
   ArrayAdapter<String> list=new ArrayAdapter<>(this,android.R.layout.simple_spinner_dropdown_item,names);picker.setAdapter(list);
   if(pcPicker!=null)pcPicker.setAdapter(new ArrayAdapter<>(this,android.R.layout.simple_spinner_dropdown_item,names));
  }catch(SecurityException e){status.setText("Hãy cấp quyền Bluetooth.");}
 }
 void update(){
  if(prefs==null||status==null)return;
  boolean running=ReceiverService.isRunning();
  String message=prefs.getString("status","Chưa bật chế độ nhận.");
  statusPill.setText(running?"Đang nhận Wi-Fi":"Chế độ nhận tắt");
  status.setText(running?message:("Chế độ nhận đã tắt. "+message));
  start.setEnabled(!running);stop.setEnabled(running);picker.setEnabled(!running);
  loadSuggestions();renderQr();loadSpeed();loadPublicSecurity();
 }
 void openSettingsSafe(String action){
  try{startActivity(new Intent(action));}
  catch(ActivityNotFoundException e){try{startActivity(new Intent(Settings.ACTION_SETTINGS));}catch(RuntimeException ignored){}}
 }
 static String bandFromFreq(int freq){
  if(freq>=2400&&freq<=2500)return "2.4 GHz";
  if(freq>=5000&&freq<=5900)return "5 GHz";
  if(freq>=5925&&freq<=7125)return "6 GHz";
  return "Không rõ";
 }
 static int channelFromFreq(int freq){
  if(freq>=2412&&freq<=2472)return (freq-2407)/5;
  if(freq==2484)return 14;
  if(freq>=5170&&freq<=5825)return (freq-5000)/5;
  if(freq>=5955&&freq<=7115)return (freq-5950)/5;
  return 0;
 }
 static String wifiStandardLabel(int std){
  if(std==ScanResult.WIFI_STANDARD_11AX)return "Wi-Fi 6";
  if(std==ScanResult.WIFI_STANDARD_11AC)return "Wi-Fi 5";
  if(std==ScanResult.WIFI_STANDARD_11N)return "Wi-Fi 4";
  if(std==8)return "Wi-Fi 7";
  if(std==ScanResult.WIFI_STANDARD_LEGACY)return "Wi-Fi cũ (a/b/g)";
  return "802.11";
 }
 void loadSpeed(){
  if(speedInfo==null)return;
  String text="Không đọc được Wi-Fi. Kiểm tra Wi-Fi đang bật.";
  try{
   WifiManager wifi=(WifiManager)getApplicationContext().getSystemService(WIFI_SERVICE);
   if(wifi!=null){
    WifiInfo info=wifi.getConnectionInfo();
    int speedMbps=info.getLinkSpeed();
    int rssi=info.getRssi();
    if(rssi==0||rssi<-100){speedInfo.setText("Điện thoại chưa kết nối Wi-Fi. Mở Cài đặt Wi-Fi và kết nối trước khi chẩn đoán.");return;}
    String quality=rssi>=-55?"Tốt":(rssi>=-67?"Khá":(rssi>=-80?"Trung bình":"Yếu"));
    int freq=info.getFrequency();
    String band=bandFromFreq(freq);
    int ch=channelFromFreq(freq);
    String std=wifiStandardLabel(info.getWifiStandard());
    StringBuilder sb=new StringBuilder();
    sb.append("Tốc độ: ").append(speedMbps).append(" Mbps · Sóng: ").append(rssi).append(" dBm (").append(quality).append(")\n");
    sb.append("Băng tần: ").append(band).append(ch>0?" (Kênh "+ch+")":"").append(" · Chuẩn: ").append(std);
    if(rssi<-75)sb.append("\n• Cảnh báo: Sóng yếu, dễ chập chờn — nên lại gần modem hoặc đặt cục Mesh hợp lý hơn.");
    if("2.4 GHz".equals(band))sb.append("\n• Gợi ý tăng tốc: Đang dùng 2.4 GHz (dễ nhiễu). Nếu modem có 5 GHz, chuyển sang 5 GHz để đạt tốc độ cao hơn.");
    text=sb.toString();
   }
  }catch(RuntimeException ignored){}
  speedInfo.setText(text);
 }
 void loadPublicSecurity(){
  if(securityInfo==null)return;
  try{
   int passed=0;
   StringBuilder sb=new StringBuilder();
   boolean encOk=true;
   String encMsg="Không xác định (Android 11)";
   WifiManager wifi=wifi();
   if(wifi!=null&&Build.VERSION.SDK_INT>=31){
    WifiInfo info=wifi.getConnectionInfo();
    if(info!=null){
     int sec=info.getCurrentSecurityType();
     if(sec==WifiInfo.SECURITY_TYPE_OPEN||sec==WifiInfo.SECURITY_TYPE_WEP){
      encOk=false;
      encMsg="CẢNH BÁO: Wi-Fi mở/WEP không mã hóa — rất nguy hiểm!";
     } else if(sec==WifiInfo.SECURITY_TYPE_UNKNOWN){
      encMsg="Chưa xác định loại bảo mật Wi-Fi.";
     } else {
      encMsg="An toàn (có mã hóa WPA2/WPA3/OWE).";
     }
    }
   }
   if(encOk)passed++;
   sb.append(encOk?"[Đạt] ":"[Cảnh báo] ").append("Mã hóa Wi-Fi: ").append(encMsg).append("\n");

   boolean privateDns=false;
   boolean vpnActive=false;
   ConnectivityManager cm=(ConnectivityManager)getApplicationContext().getSystemService(CONNECTIVITY_SERVICE);
   if(cm!=null){
    Network active=cm.getActiveNetwork();
    if(active!=null){
     LinkProperties lp=cm.getLinkProperties(active);
     if(lp!=null)privateDns=lp.isPrivateDnsActive();
     NetworkCapabilities nc=cm.getNetworkCapabilities(active);
     if(nc!=null)vpnActive=nc.hasTransport(NetworkCapabilities.TRANSPORT_VPN);
    }
   }
   if(privateDns)passed++;
   sb.append(privateDns?"[Đạt] ":"[Nên bật] ").append("DNS riêng tư (Private DNS): ")
     .append(privateDns?"Đang BẬT (chống nghe lén/giả mạo DNS).":"Đang TẮT — nên đặt 1dot1dot1dot1.cloudflare-dns.com hoặc dns.google.").append("\n");
   if(vpnActive)passed++;
   sb.append(vpnActive?"[Đạt] ":"[Nên bật] ").append("VPN mã hóa lưu lượng: ")
     .append(vpnActive?"Đang BẬT.":"Đang TẮT — khuyến nghị bật VPN khi dùng Wi-Fi công cộng.");
   securityInfo.setText("Điểm an toàn Wi-Fi công cộng: "+passed+"/3\n"+sb);
  }catch(RuntimeException e){
   securityInfo.setText("Không đọc được trạng thái bảo mật mạng.");
  }
 }
 String ssidOf(WifiNetworkSuggestion s){
  try{ return String.valueOf(s.getSsid()); }catch(RuntimeException e){ return "—"; }
 }
 void loadSuggestions(){
  if(suggestionList==null)return;
  List<String> names=new ArrayList<>();
  try{
   WifiManager wifi=(WifiManager)getApplicationContext().getSystemService(WIFI_SERVICE);
   currentSuggestions.clear();
   if(wifi!=null)currentSuggestions.addAll(wifi.getNetworkSuggestions());
   for(WifiNetworkSuggestion s:currentSuggestions)names.add(ssidOf(s));
  }catch(SecurityException e){names.add("Không đọc được đề xuất (kiểm tra quyền Wi-Fi).");}
  if(names.isEmpty())names.add("Chưa có mạng nào do ICTC đề xuất");
  suggestionList.setAdapter(new ArrayAdapter<>(this,android.R.layout.simple_list_item_1,names));
  suggestionList.setChoiceMode(ListView.CHOICE_MODE_SINGLE);
 }
 WifiManager wifi(){
  return (WifiManager)getApplicationContext().getSystemService(WIFI_SERVICE);
 }
 void removeSelected(){
  int index=suggestionList==null?-1:suggestionList.getSelectedItemPosition();
  if(index<0||index>=currentSuggestions.size()){status.setText("Hãy chọn một mạng trong danh sách rồi bấm Gỡ.");return;}
  try{
   WifiManager w=wifi();if(w==null){status.setText("Không có dịch vụ Wi-Fi.");return;}
   int code=w.removeNetworkSuggestions(Collections.singletonList(currentSuggestions.get(index)));
   status.setText(code==WifiManager.STATUS_NETWORK_SUGGESTIONS_SUCCESS?"Đã gỡ đề xuất đã chọn.":"Không gỡ được đề xuất (mã "+code+").");
  }catch(SecurityException e){status.setText("Android chưa cấp quyền thao tác Wi-Fi.");}
  loadSuggestions();
 }
 void removeAll(){
  if(currentSuggestions.isEmpty()){status.setText("Không còn đề xuất nào để gỡ.");return;}
  try{
   WifiManager w=wifi();if(w==null){status.setText("Không có dịch vụ Wi-Fi.");return;}
   List<WifiNetworkSuggestion> all=new ArrayList<>(currentSuggestions);
   int code=w.removeNetworkSuggestions(all);
   status.setText(code==WifiManager.STATUS_NETWORK_SUGGESTIONS_SUCCESS?"Đã gỡ toàn bộ đề xuất do ICTC thêm.":"Không gỡ được đề xuất (mã "+code+").");
  }catch(SecurityException e){status.setText("Android chưa cấp quyền thao tác Wi-Fi.");}
  loadSuggestions();
 }
 void renderQr(){
  String payload=Protocol.lastQrPayload;
  if(payload==null){qrView.setImageDrawable(null);qrView.setVisibility(View.GONE);return;}
  int side=Math.max(dp(240),1);
  try{
   BitMatrix m=new QRCodeWriter().encode(payload,BarcodeFormat.QR_CODE,side,side);
   Bitmap b=Bitmap.createBitmap(side,side,Bitmap.Config.ARGB_8888);
   int[] row=new int[side];
   for(int y=0;y<side;y++){
    for(int x=0;x<side;x++)row[x]=m.get(x,y)?0xFF000000:0xFFFFFFFF;
    b.setPixels(row,0,side,0,y,side,1);
   }
   qrView.setImageBitmap(b);qrView.setVisibility(View.VISIBLE);
  }catch(com.google.zxing.WriterException|RuntimeException e){
   qrView.setImageDrawable(null);qrView.setVisibility(View.GONE);
  }
 }
 @SuppressLint("MissingPermission")
 void sendReverse(){
  if(!hasBluetooth()){ensurePermission();return;}
  int pos=pcPicker==null?-1:pcPicker.getSelectedItemPosition();
  if(pos<0||pos>=devices.size()){status.setText("Hãy chọn máy tính đã ghép nối để gửi.");return;}
  String ssid=inSsid.getText().toString().trim(), password=inPass.getText().toString();
  byte[] frame;
  try{frame=Protocol.encode(ssid,password);}
  catch(IllegalArgumentException e){status.setText("Kiểm tra tên mạng (1–32 ký tự) và mật khẩu (8–63 ký tự ASCII).");return;}
  BluetoothDevice target=devices.get(pos);
  status.setText("Đang gửi Wi-Fi về "+target.getName()+" qua Bluetooth bảo mật…");
  new Thread(()->{
   String message;
   try{
    BluetoothManager manager=(BluetoothManager)getSystemService(BLUETOOTH_SERVICE);
    BluetoothAdapter adapter=manager.getAdapter();
    if(adapter==null||!adapter.isEnabled())throw new java.io.IOException("Bluetooth đang tắt.");
    try{adapter.cancelDiscovery();}catch(SecurityException ignored){}
    BluetoothSocket socket=target.createRfcommSocketToServiceRecord(Protocol.SERVICE_ID);
    try{
     socket.connect();
     java.io.OutputStream out=socket.getOutputStream();
     out.write(frame);out.flush();
     byte code=Protocol.readAck(socket.getInputStream());
     message=code==0?"Windows đã nhận và kết nối Wi-Fi. Kiểm tra trạng thái Wi-Fi trên máy tính."
       :(code==1?"Máy tính từ chối dữ liệu. Kiểm tra SSID và mật khẩu."
       :"Máy tính chưa kết nối được Wi-Fi. Xem trạng thái trong ứng dụng Windows.");
    } finally{java.util.Arrays.fill(frame,(byte)0);ReceiverService.close(socket);}
   }catch(java.io.IOException|SecurityException e){message="Không gửi được về máy tính. Kiểm tra chế độ nhận trên Windows và ghép nối Bluetooth.";}
   String finalMessage=message;
   runOnUiThread(()->{status.setText(finalMessage);inPass.setText("");});
  },"ICTC-Reverse").start();
 }
 @SuppressLint("MissingPermission")
 void begin(){
  if(!hasBluetooth()){ensurePermission();return;}
  if(devices.isEmpty()||picker.getSelectedItemPosition()<0||picker.getSelectedItemPosition()>=devices.size()){status.setText("Hãy ghép nối và chọn máy tính.");return;}
  BluetoothDevice d=devices.get(picker.getSelectedItemPosition());
  new android.app.AlertDialog.Builder(this).setTitle("Cho phép máy tính gửi Wi-Fi?")
    .setMessage("Chỉ nhận cấu hình từ "+d.getName()+". Chế độ nhận sẽ chạy đến khi bạn dừng. Android có thể yêu cầu cấp quyền kết nối lần đầu.")
    .setNegativeButton("Hủy",null).setPositiveButton("Cho phép",(a,b)->{
       Intent i=new Intent(this,ReceiverService.class);i.putExtra("peer",d.getAddress());
       try{startForegroundService(i);}catch(RuntimeException e){status.setText("Không khởi động được chế độ nhận. Kiểm tra quyền Bluetooth.");}
       if(Build.VERSION.SDK_INT>=33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED)
           requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},11);
     }).show();
 }
}
