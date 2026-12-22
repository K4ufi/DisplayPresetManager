// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Display Preset Manager contributors
// See LICENSE.txt in the distribution for the complete license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DisplayPresetManager
{
	// A data-only reader for ordinary Regedit exports. Never invoke reg.exe,
	// shell-open the file, or apply any registry keys from the backup.
	internal static class RivaTunerBackup
	{
		private const int MaxFileBytes=8*1024*1024, MaxRecords=5000, MaxValueCharacters=65536;
		private const string RegistryPrefix=@"HKEY_LOCAL_MACHINE\\SOFTWARE\\(?:WOW6432Node\\)?Unwinder\\RivaTuner";
		private static readonly Regex SchemesPath=new Regex(@"\A"+RegistryPrefix+@"\\Color\\Devices\\//\./(?<display>DISPLAY[0-9]+)\\Schemes\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
		private static readonly Regex LauncherPath=new Regex(@"\A"+RegistryPrefix+@"\\Launcher\\(?<entry>[^\\]+)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
		private static readonly Regex LegacyRoot=new Regex(@"\A"+RegistryPrefix+@"(?:\\|\z)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

		internal static List<LegacyRivaTuner.Scheme> Read(string path)
		{
			using(FileStream stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
			{
				if(stream.Length>MaxFileBytes)throw new InvalidDataException("This registry backup is larger than 8 MB. Export only the RivaTuner registry keys.");
				// Version 5 exports are normally UTF-16LE with a BOM. Also accept
				// UTF-8 exports and old REGEDIT4 files using the local ANSI code page.
				byte[] prefix=new byte[8];
				int count=stream.Read(prefix,0,prefix.Length);stream.Position=0;
				Encoding encoding=count==8 && Encoding.ASCII.GetString(prefix)=="REGEDIT4"?Encoding.Default:new UTF8Encoding(false,true);
				using(StreamReader reader=new StreamReader(stream,encoding,true))
					return Parse(reader.ReadToEnd());
			}
		}

		internal static List<LegacyRivaTuner.Scheme> Parse(string text)
		{
			if(text==null || text.Length>MaxFileBytes)throw new InvalidDataException("Registry backup is missing or too large.");
			List<LegacyRivaTuner.Scheme> schemes=new List<LegacyRivaTuner.Scheme>();
			Dictionary<string,LegacyRivaTuner.LauncherLink> launchers=new Dictionary<string,LegacyRivaTuner.LauncherLink>(StringComparer.OrdinalIgnoreCase);
			HashSet<string> assignments=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			using(StringReader reader=new StringReader(text))
			{
				string line=reader.ReadLine();int lineNumber=1,records=0;
				string header=(line??"").Trim().TrimStart((char)0xFEFF);
				if(!header.Equals("Windows Registry Editor Version 5.00",StringComparison.OrdinalIgnoreCase) && !header.Equals("REGEDIT4",StringComparison.OrdinalIgnoreCase))
					throw InvalidLine(1,"This is not a supported Windows registry export.");
				string section="",display=null;
				LegacyRivaTuner.LauncherLink launcher=null;
				while((line=reader.ReadLine())!=null)
				{
					lineNumber++;
					string item=line.Trim();
					if(item.Length==0 || item.StartsWith(";",StringComparison.Ordinal) || item.StartsWith("#",StringComparison.Ordinal))continue;
					if(item.StartsWith("[",StringComparison.Ordinal))
					{
						display=null;launcher=null;section="";
						if(!item.EndsWith("]",StringComparison.Ordinal))
							throw InvalidLine(lineNumber,"A registry section is missing its closing bracket.");
						section=item.Substring(1,item.Length-2);
						if(section.StartsWith("-",StringComparison.Ordinal) && LegacyRoot.IsMatch(section.Substring(1)))
							throw InvalidLine(lineNumber,"RivaTuner key-deletion instructions are not supported in a backup.");
						Match schemeMatch=SchemesPath.Match(section),launcherMatch=LauncherPath.Match(section);
						if(schemeMatch.Success)display=schemeMatch.Groups["display"].Value.ToUpperInvariant();
						else if(launcherMatch.Success)
						{
							if(!launchers.TryGetValue(section,out launcher))
							{
								if(launchers.Count>=MaxRecords)throw InvalidLine(lineNumber,"Too many Launcher entries.");
								launcher=new LegacyRivaTuner.LauncherLink();launchers.Add(section,launcher);
							}
						}
						continue;
					}
					if(display==null && launcher==null)continue; // unrelated data is never interpreted
					int startLine=lineNumber;
					string name,payload;
					ReadAssignment(item,lineNumber,out name,out payload);
					if(payload.EndsWith(@"\",StringComparison.Ordinal))
					{
						if(!payload.StartsWith("hex",StringComparison.OrdinalIgnoreCase))
							throw InvalidLine(startLine,"Only hexadecimal data may continue over multiple lines.");
						StringBuilder joined=new StringBuilder();
						while(payload.EndsWith(@"\",StringComparison.Ordinal))
						{
							joined.Append(payload.Substring(0,payload.Length-1));
							if(joined.Length>MaxValueCharacters)throw InvalidLine(startLine,"A registry value is too large.");
							line=reader.ReadLine();lineNumber++;
							if(line==null)throw InvalidLine(startLine,"A registry value is incomplete.");
							payload=line.Trim();
							if(payload.Length==0 || payload.StartsWith("[",StringComparison.Ordinal) || payload.StartsWith(";",StringComparison.Ordinal))
								throw InvalidLine(startLine,"A registry value is incomplete.");
						}
						joined.Append(payload);payload=joined.ToString();
					}
					if(payload.Length>MaxValueCharacters)throw InvalidLine(startLine,"A registry value is too large.");
					if(payload=="-")throw InvalidLine(startLine,"RivaTuner value-deletion instructions are not supported in a backup.");
					if(!assignments.Add(section+"\0"+name))
						throw InvalidLine(startLine,"The same registry value appears more than once. Export a fresh backup.");
					if(display!=null)
					{
						if(++records>MaxRecords)throw InvalidLine(startLine,"Too many RivaTuner scheme records.");
						byte[] data=null;
						int offset=payload.StartsWith("hex:",StringComparison.OrdinalIgnoreCase)?4:payload.StartsWith("hex(3):",StringComparison.OrdinalIgnoreCase)?7:0;
						if(offset>0)data=ReadBinary(payload.Substring(offset),startLine);
						LegacyRivaTuner.AddScheme(schemes,name,display,data);
					}
					else
					{
						if(name.Equals("ColorScheme",StringComparison.OrdinalIgnoreCase))
							launcher.ColorScheme=ReadString(payload,startLine);
						else if(name.Equals("ColorSchemeType",StringComparison.OrdinalIgnoreCase))
							launcher.ColorSchemeType=ReadDword(payload,startLine);
						else if(name.Equals("HotKey",StringComparison.OrdinalIgnoreCase))
							launcher.HotKey=ReadDword(payload,startLine);
					}
				}
			}
			LegacyRivaTuner.AssociateLinks(schemes,launchers.Values);
			return schemes.OrderBy(delegate(LegacyRivaTuner.Scheme scheme){return scheme.Name;},StringComparer.OrdinalIgnoreCase).ToList();
		}
		private static InvalidDataException InvalidLine(int lineNumber,string reason)
		{
			return new InvalidDataException("Registry backup line "+lineNumber+": "+reason);
		}
		private static string ReadQuoted(string text,ref int position,int lineNumber)
		{
			if(position>=text.Length || text[position++]!='"')throw InvalidLine(lineNumber,"Expected a quoted registry string.");
			StringBuilder value=new StringBuilder();
			while(position<text.Length)
			{
				char character=text[position++];
				if(character=='"')return value.ToString();
				if(character=='\\')
				{
					if(position>=text.Length)throw InvalidLine(lineNumber,"Incomplete escape in a registry string.");
					character=text[position++];
					if(character!='\\' && character!='"')throw InvalidLine(lineNumber,"Unsupported escape in a registry string.");
				}
				value.Append(character);
			}
			throw InvalidLine(lineNumber,"A quoted registry string was not closed.");
		}
		private static void ReadAssignment(string line,int lineNumber,out string name,out string payload)
		{
			int position=0;
			name=line.StartsWith("@",StringComparison.Ordinal)?"":ReadQuoted(line,ref position,lineNumber);
			if(line.StartsWith("@",StringComparison.Ordinal))position++;
			while(position<line.Length && char.IsWhiteSpace(line[position]))position++;
			if(position>=line.Length || line[position++]!='=')throw InvalidLine(lineNumber,"Expected a registry value assignment.");
			payload=line.Substring(position).Trim();
			if(payload.Length==0)throw InvalidLine(lineNumber,"Missing registry value data.");
		}
		private static string ReadString(string payload,int lineNumber)
		{
			if(!payload.StartsWith("\"",StringComparison.Ordinal))return null;
			int position=0;string value=ReadQuoted(payload,ref position,lineNumber);
			if(payload.Substring(position).Trim().Length!=0)throw InvalidLine(lineNumber,"Unexpected text after a registry string.");
			return value;
		}
		private static uint? ReadDword(string payload,int lineNumber)
		{
			if(!payload.StartsWith("dword:",StringComparison.OrdinalIgnoreCase))return null;
			string digits=payload.Substring(6).Trim();uint value;
			if(digits.Length<1 || digits.Length>8 || !uint.TryParse(digits,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out value))
				throw InvalidLine(lineNumber,"Invalid DWORD value.");
			return value;
		}
		private static byte[] ReadBinary(string payload,int lineNumber)
		{
			if(payload.Trim().Length==0)return new byte[0];
			string[] parts=payload.Split(',');byte[] data=new byte[parts.Length];
			for(int index=0;index<parts.Length;index++)
			{
				string token=parts[index].Trim();
				if(token.Length!=2 || !byte.TryParse(token,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out data[index]))
					throw InvalidLine(lineNumber,"Invalid hexadecimal byte in a color scheme.");
			}
			return data;
		}
	}
}
