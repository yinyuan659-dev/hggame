# DexScan.ps1 - extract DEX type descriptors and string table (plaintext)
param(
  [Parameter(Mandatory=$true)][string]$Path,
  [Parameter(Mandatory=$true)][string]$OutPrefix
)

Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Text;

public static class Dex {
    static uint U32(byte[] d, int o){ return (uint)(d[o] | (d[o+1]<<8) | (d[o+2]<<16) | (d[o+3]<<24)); }
    static int ULeb(byte[] d, ref int o){
        int result=0, shift=0; byte b;
        do { b=d[o++]; result |= (b & 0x7f) << shift; shift+=7; } while((b & 0x80)!=0);
        return result;
    }
    public static void Parse(string path, string outPrefix){
        byte[] d = File.ReadAllBytes(path);
        uint stringIdsSize = U32(d,0x38);
        uint stringIdsOff  = U32(d,0x3c);
        uint typeIdsSize   = U32(d,0x40);
        uint typeIdsOff    = U32(d,0x44);
        // read all strings
        string[] strings = new string[stringIdsSize];
        var swS = new StreamWriter(outPrefix+"_strings.txt", false, new UTF8Encoding(false));
        for (uint i=0;i<stringIdsSize;i++){
            uint so = U32(d,(int)(stringIdsOff + i*4));
            int o = (int)so;
            int len = ULeb(d, ref o); // utf16 units
            // read MUTF-8 until null
            int startB = o;
            while(d[o]!=0) o++;
            string s = DecodeMutf8(d, startB, o-startB);
            strings[i]=s;
            swS.Write(s); swS.Write('\n');
        }
        swS.Flush(); swS.Close();
        // type descriptors
        var swT = new StreamWriter(outPrefix+"_types.txt", false, new UTF8Encoding(false));
        for (uint i=0;i<typeIdsSize;i++){
            uint idx = U32(d,(int)(typeIdsOff + i*4));
            if (idx < strings.Length){ swT.Write(strings[idx]); swT.Write('\n'); }
        }
        swT.Flush(); swT.Close();
        Console.WriteLine("strings="+stringIdsSize+" types="+typeIdsSize);
    }
    static string DecodeMutf8(byte[] d, int start, int len){
        // treat as UTF-8 (close enough for class names / ascii strings)
        return Encoding.UTF8.GetString(d, start, len);
    }
}
"@
[Dex]::Parse($Path, $OutPrefix)
