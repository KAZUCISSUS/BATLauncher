package jp.kazucissus.batlauncher;

import java.net.URI;
import java.util.Locale;

final class Endpoint {
    static String normalize(String value)throws Exception{
        URI uri=new URI(value.trim());
        String host=uri.getHost();String path=uri.getRawPath();
        if(!"https".equalsIgnoreCase(uri.getScheme())||host==null||!host.toLowerCase(Locale.ROOT).endsWith(".ts.net")||uri.getRawUserInfo()!=null||uri.getRawQuery()!=null||uri.getRawFragment()!=null||(uri.getPort()!=-1&&uri.getPort()!=443)||(path!=null&&!path.isEmpty()&&!path.equals("/")))
            throw new IllegalArgumentException("Tailscale Serveの https://PC名.ネットワーク.ts.net を入力してください。");
        return "https://"+host.toLowerCase(Locale.ROOT);
    }
}
