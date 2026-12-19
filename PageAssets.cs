using System.Text;
namespace ContentRequests;
public static class PageAssets
{
    private static readonly Lazy<byte[]> RequestsPage=new(()=>Render("requests"));
    private static readonly Lazy<byte[]> IssuesPage=new(()=>Render("issues"));
    public static byte[] Requests()=>RequestsPage.Value;
    public static byte[] Issues()=>IssuesPage.Value;
    private static byte[] Render(string page)
    {
        string Read(string name){using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("ContentRequests."+name)??throw new InvalidOperationException("Page resource absent.");using var reader=new StreamReader(stream);return reader.ReadToEnd();}
        var html=Read(page+".html");
        if(!html.Contains("<!--MEDIA_SUPPORT_SCRIPT-->"))throw new InvalidOperationException("Page script marker absent.");
        return Encoding.UTF8.GetBytes(html.Replace("<!--MEDIA_SUPPORT_SCRIPT-->","<script>\n(function(){\n"+Read("page-common.js")+"\n"+Read(page+".js")+"\n})();\n</script>"));
    }
}
