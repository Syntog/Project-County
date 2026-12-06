using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace ProjectCounty.Foundation
{
    public static class DebugReportPrivacy
    {
        const RegexOptions Options=RegexOptions.Compiled|RegexOptions.CultureInvariant|RegexOptions.IgnoreCase;
        static readonly Regex Url=new(@"\b(?:https?|wss?|ftp)://[^\s<>""']+",Options);
        static readonly Regex Authorization=new(@"\b(?:Bearer|Basic)\s+[^\s,;""']+",Options);
        static readonly Regex Credentials=new(
            @"(\b(?:access.token|auth.token|api.key|authorization|password|token|secret|username|player.name)\b\s*[:=]\s*)(?:""[^""\r\n]*""|'[^'\r\n]*'|[^\s,;]+)",Options);
        static readonly Regex WindowsPath=new(@"(?<![\w])(?:[a-z]:[\\/]|\\\\)[^\r\n""'<>|]*",Options);
        static readonly Regex UserPath=new(@"(?<![\w:/])/(?:home|Users|private|var/folders|tmp)/[^\r\n""'<>|]*",Options);
        static readonly Regex IPv4=new(@"(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?::\d{1,5})?(?![\w.])",Options);
        static readonly Regex IPv6=new(@"(?<![\w:])\[?[0-9a-f:.]+(?:%[\w.-]+)?\]?(?::\d{1,5})?(?![\w:])",Options);
        static readonly Regex TailnetHost=new(@"\b(?:[\w-]+\.)+ts\.net\b(?::\d{1,5})?",Options);

        public static string Redact(string value,params string[] sensitiveValues)
        {
            if(string.IsNullOrEmpty(value))return value??string.Empty;
            value=Url.Replace(value,"[url]");
            value=Authorization.Replace(value,"[redacted]");
            value=Credentials.Replace(value,"$1[redacted]");
            value=WindowsPath.Replace(value,"[path]");
            value=UserPath.Replace(value,"[path]");
            value=IPv6.Replace(value,RedactIPv6);
            value=IPv4.Replace(value,match=>{
                string address=match.Value.Split(':')[0];
                return IPAddress.TryParse(address,out _)?"[address]":match.Value;
            });
            value=TailnetHost.Replace(value,"[address]");
            if(sensitiveValues!=null)
                foreach(string secret in sensitiveValues.Where(x=>!string.IsNullOrWhiteSpace(x)).OrderByDescending(x=>x.Length))
                    value=Regex.Replace(value,@"(?<!\w)"+Regex.Escape(secret.Trim())+@"(?!\w)","[redacted]",
                        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            return value;
        }

        static string RedactIPv6(Match match)
        {
            string value=match.Value;
            if(value.IndexOf(':')<0)return value;
            int bracket=value.IndexOf(']');
            string address=bracket>=0?value.Substring(1,bracket-1):value;
            int zone=address.IndexOf('%');
            if(zone>=0)address=address.Substring(0,zone);
            return IPAddress.TryParse(address,out var ip)&&ip.AddressFamily==AddressFamily.InterNetworkV6?"[address]":value;
        }
    }
}
