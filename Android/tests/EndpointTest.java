package jp.kazucissus.batlauncher;
public class EndpointTest {
    public static void main(String[] args)throws Exception{
        if(!Endpoint.normalize("https://Host.tailnet.ts.net/").equals("https://host.tailnet.ts.net"))throw new AssertionError("Valid URL");
        for(String value:new String[]{"http://host.tailnet.ts.net","https://host.tailnet.ts.net.evil.test","https://evil.test","https://user@host.tailnet.ts.net","https://host.tailnet.ts.net?redirect=1","https://host.tailnet.ts.net/path","https://host.tailnet.ts.net:8443","https://host.tailnet.ts.net#x"}){
            boolean denied=false;try{Endpoint.normalize(value);}catch(Exception e){denied=true;}
            if(!denied)throw new AssertionError(value);
        }
        System.out.println("Android HTTPS tailnet endpoint validation: PASS");
    }
}
