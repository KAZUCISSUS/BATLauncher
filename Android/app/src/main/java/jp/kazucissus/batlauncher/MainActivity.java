package jp.kazucissus.batlauncher;

import android.app.Activity;
import android.app.AlertDialog;
import android.os.Bundle;
import android.os.Build;
import android.view.WindowInsets;
import android.os.Handler;
import android.os.Looper;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.content.Context;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.widget.*;
import org.json.*;
import java.net.URL;
import javax.net.ssl.HttpsURLConnection;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class MainActivity extends Activity {
    private final int BG=0xff101821, PANEL=0xff1e2b39, INK=0xffe8f0f7, MUTED=0xffa4b8cb, ACCENT=0xff73deb0, WARN=0xffffc879;
    private LinearLayout root,body,nav;
    private ScrollView scroll;
    private TextView connection,selectionLabel;
    private final Handler ui=new Handler(Looper.getMainLooper());
    private final ExecutorService io=Executors.newSingleThreadExecutor();
    private String endpoint="",token="",screen="connect",folder="",parent="",query="";
    private int epoch=0,next=-1;
    private boolean pollPending=false,active=false,starting=false;
    private JSONObject state=new JSONObject();
    private JSONArray entries=new JSONArray();
    private final LinkedHashSet<String> selected=new LinkedHashSet<>();
    interface Result {void accept(JSONObject result);}
    interface Failure {void accept(String error);}
    @Override public void onCreate(Bundle b){
        super.onCreate(b);
        endpoint=getPreferences(MODE_PRIVATE).getString("endpoint","");
        connectScreen();
    }
    @Override protected void onResume(){super.onResume();active=true;ui.removeCallbacks(poller);ui.postDelayed(poller,3000);}
    @Override protected void onPause(){active=false;ui.removeCallbacks(poller);super.onPause();}
    @Override protected void onDestroy(){ui.removeCallbacksAndMessages(null);epoch++;token="";io.shutdownNow();super.onDestroy();}
    private final Runnable poller=new Runnable(){public void run(){
        if(!active)return;
        if(screen.equals("jobs")&&!token.isEmpty()&&!pollPending){pollPending=true;refreshState(false,()->{if(screen.equals("jobs"))showJobs();},()->pollPending=false);}
        ui.postDelayed(this,3500);
    }};
    private int dp(float n){return (int)(n*getResources().getDisplayMetrics().density+.5f);}
    private GradientDrawable bg(int color,float radius){GradientDrawable d=new GradientDrawable();d.setColor(color);d.setCornerRadius(dp(radius));return d;}
    private LinearLayout column(){LinearLayout v=new LinearLayout(this);v.setOrientation(LinearLayout.VERTICAL);return v;}
    private LinearLayout row(){LinearLayout v=new LinearLayout(this);v.setOrientation(LinearLayout.HORIZONTAL);v.setGravity(Gravity.CENTER_VERTICAL);return v;}
    private TextView text(String value,int size,int color){TextView t=new TextView(this);t.setText(value);t.setTextColor(color);t.setTextSize(size);t.setPadding(dp(2),dp(3),dp(2),dp(3));return t;}
    private TextView heading(String value){TextView t=text(value,20,INK);t.setTypeface(null,Typeface.BOLD);return t;}
    private Button button(String label,Runnable run){
        Button b=new Button(this);b.setText(label);b.setTextColor(INK);b.setTextSize(14);b.setAllCaps(false);b.setMinHeight(dp(46));b.setBackgroundTintList(android.content.res.ColorStateList.valueOf(PANEL));b.setOnClickListener(v->run.run());return b;
    }
    private void add(LinearLayout where,View v){LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-1,-2);p.bottomMargin=dp(6);where.addView(v,p);}
    private void flex(LinearLayout where,View v){LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(0,-2,1);p.setMargins(dp(2),0,dp(2),0);where.addView(v,p);}
    private void toast(String msg){Toast.makeText(this,msg,Toast.LENGTH_LONG).show();}
    private void shell(String page){
        screen=page;root=column();root.setBackgroundColor(BG);root.setPadding(dp(14),dp(12),dp(14),dp(8));
        add(root,heading("BAT Launcher"));
        connection=text(token.isEmpty()?"未接続":state.optString("computer","PC")+"  •  "+state.optString("version",""),14,token.isEmpty()?MUTED:ACCENT);add(root,connection);
        scroll=new ScrollView(this);scroll.setFillViewport(false);body=column();scroll.addView(body);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        nav=row();if(!page.equals("connect")){
            flex(nav,button("ファイル",()->{showFiles();browse(folder,query,0,false);}));
            flex(nav,button("ジョブ",()->{showJobs();refreshState(true,()->{if(screen.equals("jobs"))showJobs();},()->{});}));
            flex(nav,button("外観",()->{showSkins();refreshState(true,()->{if(screen.equals("skins"))showSkins();},()->{});}));
            flex(nav,button("接続",this::connectScreen));
            root.addView(nav);
        }
        if(Build.VERSION.SDK_INT>=35){
            root.setOnApplyWindowInsetsListener((view,insets)->{
                android.graphics.Insets bars=insets.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());
                android.graphics.Insets keyboard=insets.getInsets(WindowInsets.Type.ime());
                view.setPadding(dp(14)+bars.left,dp(12)+bars.top,dp(14)+bars.right,dp(8)+Math.max(bars.bottom,keyboard.bottom));
                return insets;
            });
        }
        setContentView(root);root.requestApplyInsets();
    }
    private EditText field(String hint,String value,int type){EditText t=new EditText(this);t.setSingleLine(true);t.setHint(hint);t.setText(value);t.setTextColor(INK);t.setHintTextColor(MUTED);t.setInputType(type);return t;}
    private void connectScreen(){
        shell("connect");add(body,heading("PC接続"));
        add(body,text("Tailscaleを接続し、PCのLauncherで発行したペアリングキーを入力。キーは端末に永続保存しません。",14,MUTED));
        EditText server=field("https://pc-name.tailnet.ts.net",endpoint,InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_URI);
        EditText key=field("64文字のペアリングキー",token,InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);
        add(body,server);add(body,key);
        Button connect=button("接続する",()->{
            try{
                String newEndpoint=Endpoint.normalize(server.getText().toString());
                String newToken=key.getText().toString().trim();
                if(!newToken.matches("[0-9a-f]{64}"))throw new IllegalArgumentException("ペアリングキーが不正です。");
                epoch++;pollPending=false;starting=false;endpoint=newEndpoint;token=newToken;selected.clear();folder="";parent="";query="";next=-1;entries=new JSONArray();state=new JSONObject();
                getPreferences(MODE_PRIVATE).edit().putString("endpoint",endpoint).apply();
                connection.setText("接続確認中…");
                refreshState(true,()->{if(screen.equals("connect")){showFiles();browse("","",0,false);}},()->{});
            }catch(Exception ex){toast(ex.getMessage());}
        });add(body,connect);
        add(body,button("切断・キー消去",()->{epoch++;token="";state=new JSONObject();selected.clear();starting=false;pollPending=false;connectScreen();}));
        add(body,text("PC側：BAT Launcher → タイトルまたは「外観」を右クリック → Android 遠隔操作を有効化",14,MUTED));
    }
    private void api(String route,JSONObject data,Result ok,Failure fail){
        if(token.isEmpty()){fail.accept("接続してください。");return;}
        final String base=endpoint,secret=token;final int requestEpoch=epoch;
        io.execute(()->{
            HttpsURLConnection conn=null;
            try{
                conn=(HttpsURLConnection)new URL(base+route).openConnection();conn.setInstanceFollowRedirects(false);
                conn.setConnectTimeout(7000);conn.setReadTimeout(26000);
                conn.setRequestProperty("Authorization","Bearer "+secret);
                conn.setRequestProperty("Accept","application/json");
                if(data!=null){
                    byte[] payload=data.toString().getBytes(StandardCharsets.UTF_8);
                    conn.setRequestMethod("POST");conn.setDoOutput(true);conn.setRequestProperty("Content-Type","application/json; charset=utf-8");conn.setFixedLengthStreamingMode(payload.length);
                    try(OutputStream out=conn.getOutputStream()){out.write(payload);}
                }
                int code=conn.getResponseCode();
                InputStream raw=code==200?conn.getInputStream():conn.getErrorStream();
                String response="";
                if(raw!=null)try(InputStream in=raw;ByteArrayOutputStream bytes=new ByteArrayOutputStream()){
                    byte[] buf=new byte[4096];int n;while((n=in.read(buf))!=-1){if(bytes.size()+n>2_000_000)throw new IOException("応答サイズ上限");bytes.write(buf,0,n);}response=bytes.toString("UTF-8");
                }
                JSONObject result;
                try{result=new JSONObject(response);}catch(JSONException e){throw new IOException("PC側の応答を確認してください (HTTP "+code+")");}
                if(code!=200)throw new IOException(result.optString("error","HTTP "+code));
                ui.post(()->{if(epoch==requestEpoch&&!isFinishing())ok.accept(result);});
            }catch(Exception ex){String message=ex.getMessage()==null?"接続に失敗しました。":ex.getMessage();ui.post(()->{if(epoch==requestEpoch&&!isFinishing())fail.accept(message);});}
            finally{if(conn!=null)conn.disconnect();}
        });
    }
    private void refreshState(boolean notify,Runnable after,Runnable finallyRun){
        api("/v1/state",null,result->{state=result;finallyRun.run();after.run();},error->{finallyRun.run();if(connection!=null)connection.setText("接続エラー： "+error);if(notify)toast(error);});
    }
    private static JSONObject json(Object... kv){JSONObject o=new JSONObject();try{for(int i=0;i<kv.length;i+=2)o.put((String)kv[i],kv[i+1]);}catch(JSONException ex){throw new IllegalArgumentException(ex);}return o;}
    private void browse(String target,String filter,int offset,boolean append){
        api("/v1/browse",json("path",target,"query",filter,"offset",offset),r->{
            if(!screen.equals("files"))return;
            folder=r.optString("path");parent=r.optString("parent");query=filter;next=r.optInt("next",-1);
            JSONArray page=r.optJSONArray("items");if(page==null)page=new JSONArray();
            if(append){for(int i=0;i<page.length();i++)entries.put(page.optJSONObject(i));}else entries=page;
            showFiles();
        },this::toast);
    }
    private void showFiles(){
        shell("files");add(body,heading("ファイル選択"));
        add(body,text(folder.isEmpty()?"許可されたフォルダ":folder,13,MUTED));
        LinearLayout tools=row();flex(tools,button("上へ",()->browse(parent,"",0,false)));flex(tools,button("ルート",()->browse("","",0,false)));flex(tools,button("更新",()->browse(folder,query,0,false)));add(body,tools);
        EditText find=field("名前で絞り込み",query,InputType.TYPE_CLASS_TEXT);
        LinearLayout findRow=row();findRow.addView(find,new LinearLayout.LayoutParams(0,-2,1));findRow.addView(button("検索",()->browse(folder,find.getText().toString(),0,false)));add(body,findRow);
        selectionLabel=text("選択 "+selected.size()+" 件",16,ACCENT);add(body,selectionLabel);
        LinearLayout actions=row();flex(actions,button("選択クリア",()->{selected.clear();showFiles();}));flex(actions,button("処理を選ぶ",this::choosePreset));add(body,actions);
        if(entries.length()==0)add(body,text("表示できる項目がありません。",14,MUTED));
        for(int i=0;i<entries.length();i++){
            JSONObject item=entries.optJSONObject(i);if(item==null)continue;
            String path=item.optString("path"),name=item.optString("name");boolean directory=item.optBoolean("folder");
            LinearLayout line=row();line.setBackground(bg(PANEL,8));
            CheckBox pick=new CheckBox(this);pick.setChecked(selected.contains(path));pick.setContentDescription(name+" を選択");
            pick.setOnCheckedChangeListener((b,checked)->{if(checked){if(selected.size()>=100&&!selected.contains(path)){b.setChecked(false);toast("最大100件");return;}selected.add(path);}else selected.remove(path);selectionLabel.setText("選択 "+selected.size()+" 件");});
            line.addView(pick,new LinearLayout.LayoutParams(dp(46),-2));
            TextView label=text((directory?"▸ ":"")+name,15,INK);label.setPadding(dp(4),dp(10),dp(5),dp(10));line.addView(label,new LinearLayout.LayoutParams(0,-2,1));
            label.setOnClickListener(v->{if(directory)browse(path,"",0,false);else pick.setChecked(!pick.isChecked());});
            if(directory){Button open=button("開く",()->browse(path,"",0,false));line.addView(open,new LinearLayout.LayoutParams(dp(84),-2));}
            add(body,line);
        }
        if(next>=0)add(body,button("次の200件",()->browse(folder,query,next,true)));
    }
    private void choosePreset(){
        if(selected.isEmpty()){toast("ファイルまたはフォルダを選択してください。");return;}
        if(starting)return;
        refreshState(true,()->{
            if(!screen.equals("files"))return;
            JSONArray list=state.optJSONArray("presets");if(list==null||list.length()==0){toast("PC側で処理を許可してください。");return;}
            String[] labels=new String[list.length()];for(int i=0;i<labels.length;i++){JSONObject p=list.optJSONObject(i);labels[i]=p.optString("name")+"  ["+p.optString("extensions")+"]";}
            new AlertDialog.Builder(this).setTitle("登録済み処理").setItems(labels,(d,i)->options(list.optJSONObject(i))).setNegativeButton("取消",null).show();
        },()->{});
    }
    private Spinner spinner(String[] values,String value){Spinner s=new Spinner(this);ArrayAdapter<String> a=new ArrayAdapter<>(this,android.R.layout.simple_spinner_dropdown_item,values);s.setAdapter(a);for(int i=0;i<values.length;i++)if(values[i].equals(value))s.setSelection(i);return s;}
    private void options(JSONObject p){
        String kind=p.optString("kind");
        if(kind.equals("initial")){
            String[] names={"変更しない","Billie","Imagine Dragons","Lady Gaga"};
            new AlertDialog.Builder(this).setTitle("初期設定のステージ").setItems(names,(d,i)->confirmStart(p,json("environment",i),names[i])).setNegativeButton("取消",null).show();
        }else if(kind.equals("expert")){
            LinearLayout pane=column();pane.setPadding(dp(20),dp(8),dp(20),dp(8));
            Spinner mode=spinner(new String[]{"MIN","HYBRID","AI","ARCADE","TRAIN"},p.optString("mode"));
            Spinner action=spinner(new String[]{"Keep","Restore","RebuildExpert","Score","LightingOnly","RestoreOnly"},p.optString("action"));
            ArrayList<String> themeIds=new ArrayList<>(),themeNames=new ArrayList<>();
            for(String item:new String[]{"SKIP","SPRING","SUMMER","AUTUMN","WINTER","GOSPEL","RETRO_MEIJI","RETRO_TAISHO","RETRO_SHOWA","VOCALOID","SENGOKU","RPG","ARCAEA","DEEMO","NOTE_DUAL","NOTE_CHASE","NOTE_FUSION","DARK_TANGO","RESTORE"}){themeIds.add(item);themeNames.add(item);}
            JSONArray extraThemes=state.optJSONArray("imageThemes");
            if(extraThemes!=null)for(int j=0;j<extraThemes.length();j++){JSONObject item=extraThemes.optJSONObject(j);if(item!=null){themeIds.add(item.optString("id"));themeNames.add("画像: "+item.optString("name"));}}
            Spinner theme=spinner(themeNames.toArray(new String[0]),"");int selectedTheme=themeIds.indexOf(p.optString("theme"));if(selectedTheme>=0)theme.setSelection(selectedTheme);
            add(pane,text("生成方式",14,MUTED));add(pane,mode);add(pane,text("処理内容",14,MUTED));add(pane,action);add(pane,text("ライティング",14,MUTED));add(pane,theme);
            new AlertDialog.Builder(this).setTitle("Expert設定").setView(pane).setNegativeButton("取消",null).setPositiveButton("確認",(d,i)->{
                String m=mode.getSelectedItem().toString(),a=action.getSelectedItem().toString(),t=themeIds.get(theme.getSelectedItemPosition());confirmStart(p,json("mode",m,"action",a,"theme",t),m+" / "+a+" / "+theme.getSelectedItem().toString());
            }).show();
        }else confirmStart(p,new JSONObject(),"");
    }
    private void confirmStart(JSONObject p,JSONObject options,String details){
        ArrayList<String> snapshot=new ArrayList<>(selected);
        StringBuilder message=new StringBuilder(p.optString("name")).append("\n対象 ").append(snapshot.size()).append(" 件\n");
        if(!details.isEmpty())message.append(details).append("\n");
        for(int i=0;i<Math.min(5,snapshot.size());i++)message.append(snapshot.get(i)).append("\n");
        if(snapshot.size()>5)message.append("ほか ").append(snapshot.size()-5).append(" 件\n");
        message.append("\n既存BATの仕様通り処理します。元データの上書き・削除、譜面の下位削除、YouTubeへの公開を伴う場合があります。対象と処理を確認してください。");
        new AlertDialog.Builder(this).setTitle("処理開始の確認").setMessage(message.toString()).setNegativeButton("取消",null).setPositiveButton("実行",(d,i)->{
            if(starting)return;starting=true;
            JSONObject payload=json("preset",p.optString("id"),"paths",new JSONArray(snapshot),"confirmed",true,"requestId",UUID.randomUUID().toString());
            try{Iterator<String> keys=options.keys();while(keys.hasNext()){String k=keys.next();payload.put(k,options.get(k));}}catch(JSONException e){starting=false;toast("設定形式エラー");return;}
            api("/v1/start",payload,r->{starting=false;toast("ジョブ #"+r.optInt("id")+" を受付");selected.clear();showJobs();refreshState(true,()->{if(screen.equals("jobs"))showJobs();},()->{});},error->{starting=false;toast(error+"（結果が不明な場合はジョブ一覧を確認）");});
        }).show();
    }
    private void showJobs(){
        int old=screen.equals("jobs")&&scroll!=null?scroll.getScrollY():0;shell("jobs");add(body,heading("ジョブ一覧"));add(body,button("手動更新",()->refreshState(true,()->{if(screen.equals("jobs"))showJobs();},()->{})));
        JSONArray jobs=state.optJSONArray("jobs");if(jobs==null||jobs.length()==0)add(body,text("許可範囲のジョブはありません。",14,MUTED));
        else for(int i=0;i<jobs.length();i++){
            JSONObject j=jobs.optJSONObject(i);if(j==null)continue;int id=j.optInt("id");
            LinearLayout card=column();card.setPadding(dp(12),dp(8),dp(12),dp(8));card.setBackground(bg(PANEL,10));
            add(card,text("#"+id+"  "+j.optString("name"),17,INK));add(card,text(j.optString("status")+"  "+j.optString("label"),14,MUTED));
            int total=j.optInt("total"),done=j.optInt("done");if(total>0){ProgressBar progress=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);progress.setMax(total);progress.setProgress(done);add(card,progress);add(card,text(done+" / "+total,13,ACCENT));}
            JSONArray files=j.optJSONArray("inputs");if(files!=null){StringBuilder t=new StringBuilder();for(int k=0;k<Math.min(files.length(),3);k++)t.append(files.optString(k)).append("\n");if(files.length()>3)t.append("ほか ").append(files.length()-3).append(" 件");add(card,text(t.toString().trim(),12,MUTED));}
            if(j.optBoolean("canStop"))add(card,button("停止要求（未開始分・安全な処理区間）",()->new AlertDialog.Builder(this).setMessage("#"+id+" に停止を要求しますか？ 強制終了ではありません。").setNegativeButton("取消",null).setPositiveButton("停止要求",(d,n)->api("/v1/stop",json("id",id),r->refreshState(true,this::showJobs,()->{}),this::toast)).show()));
            JSONObject console=j.optJSONObject("console");
            if(console!=null){add(card,text(console.optString("title"),16,WARN));JSONArray choices=console.optJSONArray("options");if(choices!=null)for(int k=0;k<choices.length();k++){
                JSONObject choice=choices.optJSONObject(k);if(choice==null)continue;String label=choice.optString("label"),key=choice.optString("key");
                add(card,button(label,()->new AlertDialog.Builder(this).setTitle("BAT選択肢").setMessage("#"+id+"： "+label).setNegativeButton("取消",null).setPositiveButton("送信",(d,n)->api("/v1/console",json("id",id,"prompt",console.optString("prompt"),"key",key),r->refreshState(true,this::showJobs,()->{}),this::toast)).show()));
            }}
            add(body,card);
        }
        if(old>0)scroll.post(()->scroll.scrollTo(0,old));
    }
    private void showSkins(){
        shell("skins");add(body,heading("PC Launcherの外観"));JSONArray skins=state.optJSONArray("skins");if(skins==null)return;
        for(int i=0;i<skins.length();i++){JSONObject s=skins.optJSONObject(i);if(s==null)continue;String id=s.optString("id");add(body,button((id.equals(state.optString("skin"))?"✓  ":"")+s.optString("name"),()->api("/v1/skin",json("id",id),r->refreshState(true,()->{if(screen.equals("skins"))showSkins();},()->{}),this::toast)));}
    }
}
