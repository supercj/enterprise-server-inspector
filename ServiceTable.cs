using System.Globalization;
using System.Net;
using System.Text;

namespace Inventory;

// Both clipboard formats use the same ordered pairs of cells.
internal sealed record ServiceTable(string Markdown,string Html,int HostCount)
{
    internal static ServiceTable Create(IEnumerable<ServiceRow> services)
    {
        var markdown=new StringBuilder();
        var fragment=new StringBuilder("<table>");
        int hosts=0;
        foreach(var host in services.GroupBy(r=>r.Host,StringComparer.Ordinal)){
            var names=host.Select(r=>r.CopyName).ToArray();
            var details=host.Select(r=>r.CopyLine).ToArray();
            if(hosts>0)markdown.AppendLine();
            markdown.Append("| ").Append(CellText(names)).Append(" | ").Append(CellText(details)).Append(" |");
            if(++hosts==1)markdown.AppendLine().Append("| --- | --- |");
            fragment.Append("<tr>").Append(CellHtml(names)).Append(CellHtml(details)).Append("</tr>");
        }
        fragment.Append("</table>");
        return new(markdown.ToString(),ClipboardHtml(fragment.ToString()),hosts);
    }

    static string CellText(string[] lines)=>string.Join("<br>",lines.Select(s=>s
        .Replace("\\","\\\\").Replace("|","\\|").Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;")));

    static string CellHtml(string[] lines)
    {
        var body=string.Join("<br style=\"mso-data-placement:same-cell\"/>",lines.Select(s=>WebUtility.HtmlEncode(s)));
        return "<td style=\"vertical-align:top;white-space:normal;mso-number-format:'\\@'\">"+body+"</td>";
    }

    // CF_HTML offsets count UTF-8 bytes from the beginning of the fixed-width header.
    static string ClipboardHtml(string fragment)
    {
        const string header="Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string prefix="<html><head><meta charset=\"utf-8\"/></head><body><!--StartFragment-->";
        const string suffix="<!--EndFragment--></body></html>";
        int start=Encoding.UTF8.GetByteCount(string.Format(CultureInfo.InvariantCulture,header,0,0,0,0));
        int first=start+Encoding.UTF8.GetByteCount(prefix);
        int last=first+Encoding.UTF8.GetByteCount(fragment);
        int end=last+Encoding.UTF8.GetByteCount(suffix);
        return string.Format(CultureInfo.InvariantCulture,header,start,end,first,last)+prefix+fragment+suffix;
    }

    internal DataObject ToClipboardData()
    {
        var data=new DataObject();
        data.SetData(DataFormats.Html,false,Html);
        data.SetData(DataFormats.UnicodeText,true,Markdown);
        return data;
    }
}
