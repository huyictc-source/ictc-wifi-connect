package vn.ictc.wificonnect;
import android.app.*;
import android.annotation.SuppressLint;
import android.bluetooth.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.net.wifi.*;
import android.os.*;
import java.io.*;
import java.util.*;
import java.util.concurrent.*;

public final class ReceiverService extends Service {
 private static volatile boolean running=false;
 private volatile boolean accepting=false;
 private volatile BluetoothServerSocket server;
 private volatile BluetoothSocket active;
 private Thread worker;
 private String peer;
 private volatile String terminalStatus="Đã dừng nhận Wi-Fi.";
 private final ScheduledExecutorService timer=Executors.newSingleThreadScheduledExecutor();
 private static final String CHANNEL="ictc_receiver";
 static boolean isRunning(){return running;}
 @Override public IBinder onBind(Intent intent){return null;}
 @Override public void onCreate(){super.onCreate();NotificationManager nm=getSystemService(NotificationManager.class);nm.createNotificationChannel(new NotificationChannel(CHANNEL,"ICTC nhận Wi-Fi",NotificationManager.IMPORTANCE_LOW));}
 @Override public int onStartCommand(Intent i,int flags,int startId){
  if(running)return START_NOT_STICKY;
  if(i==null||i.getStringExtra("peer")==null){stopSelf();return START_NOT_STICKY;}
  peer=i.getStringExtra("peer");
  // Foreground service explicitly started by visible Activity.
  running=true;accepting=true;
  try {
   if(Build.VERSION.SDK_INT>=29)startForeground(41,notification("Đang chờ máy tính tin cậy"),ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE);
   else startForeground(41,notification("Đang chờ máy tính tin cậy"));
  }catch(RuntimeException e){terminalStatus="Không đủ quyền để mở dịch vụ Bluetooth.";running=false;accepting=false;setStatus(terminalStatus);stopSelf();return START_NOT_STICKY;}
  setStatus("Đang chờ máy tính tin cậy kết nối…");
  worker=new Thread(this::listen,"ICTC-RFCOMM");worker.start();return START_NOT_STICKY;
 }
 private Notification notification(String status) {
  Intent open=new Intent(this,MainActivity.class);
  PendingIntent pi=PendingIntent.getActivity(this,0,open,PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT);
  return new Notification.Builder(this,CHANNEL).setSmallIcon(android.R.drawable.ic_dialog_info).setContentTitle("ICTC WiFi Connect").setContentText(status).setContentIntent(pi).setOngoing(true).build();
 }
 private void setStatus(String value){
  getSharedPreferences("receiver_state",MODE_PRIVATE).edit().putString("status",value).apply();
  if(running)getSystemService(NotificationManager.class).notify(41,notification(value));
 }
 @SuppressLint("MissingPermission")
 private void listen(){
  try {
   BluetoothManager m=(BluetoothManager)getSystemService(BLUETOOTH_SERVICE);
   BluetoothAdapter a=m.getAdapter();
   if(a==null||!a.isEnabled()||a.getBondedDevices().stream().noneMatch(d->d.getAddress().equals(peer))) throw new IOException("Unavailable");
   BluetoothServerSocket socket=a.listenUsingRfcommWithServiceRecord("ICTC WiFi Connect",Protocol.SERVICE_ID);
   server=socket;
   if(!accepting){close(socket);return;}
   while(accepting){
    BluetoothSocket client=socket.accept();active=client;
    if(!accepting){close(client);break;}
    ScheduledFuture<?> timeout;
    try{timeout=timer.schedule(()->close(client),20,TimeUnit.SECONDS);}catch(RejectedExecutionException e){close(client);break;}
    try{
     // Secure RFCOMM API and explicit allowlist from OS-paired device. No insecure socket.
     if(client.getRemoteDevice().getBondState()!=BluetoothDevice.BOND_BONDED||!peer.equals(client.getRemoteDevice().getAddress())){Protocol.reply(client.getOutputStream(),1);continue;}
     int result;
     try{ Protocol.Credential credential=Protocol.read(client.getInputStream()); result=provision(credential); }
     catch(IOException|IllegalArgumentException ex){result=1;}
     Protocol.reply(client.getOutputStream(),result);
    }catch(IOException|SecurityException ex){if(accepting)setStatus("Phiên nhận chưa hoàn thành; có thể thử lại.");}
    finally{timeout.cancel(false);close(client);active=null;}
   }
  }catch(IOException|SecurityException ex){if(accepting){terminalStatus="Không thể mở dịch vụ nhận. Kiểm tra Bluetooth và ghép nối.";setStatus(terminalStatus);}}
  finally{close(server);if(accepting){accepting=false;running=false;stopSelf();}}
 }
 private int provision(Protocol.Credential credential){
  // Android stores suggestions; app stores no credentials and does not log them.
  try{
   WifiManager wifi=(WifiManager)getApplicationContext().getSystemService(WIFI_SERVICE);
   if(wifi==null){setStatus("Không có dịch vụ Wi-Fi.");return 3;}
   WifiNetworkSuggestion s=new WifiNetworkSuggestion.Builder().setSsid(credential.ssid).setWpa2Passphrase(credential.password).build();
   int code=wifi.addNetworkSuggestions(Collections.singletonList(s));
   if(code==WifiManager.STATUS_NETWORK_SUGGESTIONS_SUCCESS){
     try{Protocol.lastQrPayload=Protocol.wifiQr(credential.ssid,credential.password);}catch(IllegalArgumentException ignored){Protocol.lastQrPayload=null;}
     setStatus("Android đã nhận đề xuất Wi-Fi. Hãy chấp thuận nếu hệ thống hỏi; kiểm tra trạng thái Wi-Fi.");return 0;
   }
   // A duplicate isn't proof of updated credentials or a connection.
   if(code==WifiManager.STATUS_NETWORK_SUGGESTIONS_ERROR_APP_DISALLOWED){
     setStatus("Android chưa cho phép ICTC đề xuất mạng. Kiểm tra quyền Wi-Fi của ứng dụng.");return 2;
   }
   setStatus("Android chưa thêm được đề xuất (mã "+code+"). Kiểm tra cài đặt Wi-Fi.");return 3;
  }catch(SecurityException e){setStatus("Android chưa cấp quyền thao tác Wi-Fi.");return 2;}
  catch(IllegalArgumentException e){setStatus("Cấu hình Wi-Fi không được hỗ trợ.");return 1;}
 }
 static void close(Closeable c){if(c!=null)try{c.close();}catch(IOException ignored){}}
 @Override public void onDestroy(){
  accepting=false;running=false;Protocol.lastQrPayload=null;close(active);close(server);timer.shutdownNow();
  setStatus(terminalStatus);stopForeground(STOP_FOREGROUND_REMOVE);super.onDestroy();
 }
}
