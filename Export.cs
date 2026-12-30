using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Inventory;
internal static class Export
{
    const string Ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal static void Write(string path,List<ServiceRow> services){
        WriteTable(path,"服务清单",["服务器名称","运行服务","服务用途概述","服务版本","内嵌组件"],[34,34,48,32,44],services.Select(s=>new[]{s.Host,s.Service,s.ExportPurpose,s.Version,s.Components}));
    }
    internal static void WriteLedger(string path,List<ServiceRow> services){
        WriteTable(path,"服务清单",["运行服务","服务用途概述","服务版本"],[36,44,52],services.Select(s=>new[]{s.Service,s.Purpose,s.CopyLine}));
    }
    internal static void WritePorts(string path,List<string[]> ports){
        WriteTable(path,"本机端口",["服务器名称","协议","端口","本地绑定地址","绑定范围","所属进程","来源"],[35,12,12,38,23,26,23],ports);
    }
    static void WriteTable(string path,string sheet,string[] headers,int[] widths,IEnumerable<string[]> rows){
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            var data=new List<string[]>{headers};data.AddRange(rows);
            if(Path.GetExtension(path).Equals(".csv",StringComparison.OrdinalIgnoreCase)){
                static string Csv(string s){s=s.Trim();if(s.Length>0&&"+-=@".Contains(s[0]))s="'"+s;return "\""+s.Replace("\"","\"\"")+"\"";}
                File.WriteAllLines(tmp,data.Select(line=>string.Join(',',line.Select(Csv))),new UTF8Encoding(true));
            }else WriteExcel(tmp,data,sheet,widths);
            File.Move(tmp,path,true);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static void WriteExcel(string path,List<string[]> data,string sheet,int[] widths){
        using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
        void Part(string name,string source){using var sw=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false));sw.Write(source);}
        Part("[Content_Types].xml","""
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
        """);
        Part("_rels/.rels","""
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
        """);
        Part("xl/workbook.xml",$"""
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{sheet}" sheetId="1" r:id="rId1"/></sheets></workbook>
        """);
        Part("xl/_rels/workbook.xml.rels","""
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
        """);
        Part("xl/styles.xml","""
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Microsoft YaHei"/></font><font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Microsoft YaHei"/></font></fonts><fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF195DA9"/><bgColor indexed="64"/></patternFill></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1" applyNumberFormat="1"><alignment vertical="center" wrapText="1"/></xf><xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFill="1" applyFont="1" applyAlignment="1"><alignment vertical="center"/></xf></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
        """);
        using var stream=zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
        using var x=XmlWriter.Create(stream,new XmlWriterSettings{Encoding=new UTF8Encoding(false)});
        x.WriteStartElement("worksheet",Ns);
        x.WriteRaw("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><sheetFormatPr defaultRowHeight="22"/>""");
        x.WriteStartElement("cols",Ns);
        for(int c=0;c<widths.Length;c++){
            x.WriteStartElement("col",Ns);x.WriteAttributeString("min",(c+1).ToString());x.WriteAttributeString("max",(c+1).ToString());
            x.WriteAttributeString("width",widths[c].ToString());x.WriteAttributeString("customWidth","1");x.WriteEndElement();
        }x.WriteEndElement();
        x.WriteStartElement("sheetData",Ns);
        for(int r=0;r<data.Count;r++){
            x.WriteStartElement("row",Ns);x.WriteAttributeString("r",(r+1).ToString());
            for(int c=0;c<widths.Length;c++){
                x.WriteStartElement("c",Ns);x.WriteAttributeString("r",$"{(char)('A'+c)}{r+1}");x.WriteAttributeString("t","inlineStr");x.WriteAttributeString("s",r==0?"1":"0");
                x.WriteStartElement("is",Ns);x.WriteElementString("t",Ns,data[r][c]);x.WriteEndElement();x.WriteEndElement();
            }x.WriteEndElement();
        }x.WriteEndElement();x.WriteStartElement("autoFilter",Ns);x.WriteAttributeString("ref",$"A1:{(char)('A'+widths.Length-1)}{data.Count}");x.WriteEndElement();x.WriteEndElement();
    }
}
