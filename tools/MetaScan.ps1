# MetaScan.ps1 - binary analysis helpers compiled via Add-Type
param(
  [Parameter(Mandatory=$true)][string]$Mode,
  [string]$Path,
  [string]$Out,
  [int]$MinLen = 5,
  [int]$Window = 4096
)

Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

public static class Bin {
    // Extract printable ASCII runs of length >= minLen. Returns count; writes to outPath.
    public static int ScanStrings(string path, int minLen, string outPath) {
        byte[] d = File.ReadAllBytes(path);
        var sw = new StreamWriter(outPath, false, new UTF8Encoding(false));
        int count = 0;
        int start = -1;
        for (int i = 0; i <= d.Length; i++) {
            bool printable = false;
            if (i < d.Length) {
                byte b = d[i];
                printable = (b >= 0x20 && b < 0x7f);
            }
            if (printable) {
                if (start < 0) start = i;
            } else {
                if (start >= 0) {
                    int len = i - start;
                    if (len >= minLen) {
                        sw.Write(start.ToString("X8"));
                        sw.Write('\t');
                        sw.Write(len);
                        sw.Write('\t');
                        sw.Write(Encoding.ASCII.GetString(d, start, len));
                        sw.Write('\n');
                        count++;
                    }
                    start = -1;
                }
            }
        }
        sw.Flush(); sw.Close();
        return count;
    }

    // Entropy per window (bytes). Writes offset, printableRatio, entropy.
    public static void Entropy(string path, int window, string outPath) {
        byte[] d = File.ReadAllBytes(path);
        var sw = new StreamWriter(outPath, false, new UTF8Encoding(false));
        for (int off = 0; off < d.Length; off += window) {
            int end = Math.Min(off + window, d.Length);
            int n = end - off;
            int[] freq = new int[256];
            int printable = 0;
            for (int i = off; i < end; i++) {
                freq[d[i]]++;
                if (d[i] >= 0x20 && d[i] < 0x7f) printable++;
            }
            double ent = 0;
            for (int s = 0; s < 256; s++) {
                if (freq[s] == 0) continue;
                double p = (double)freq[s] / n;
                ent -= p * Math.Log(p, 2);
            }
            sw.Write(off.ToString("X8"));
            sw.Write('\t');
            sw.Write(((double)printable / n).ToString("F3"));
            sw.Write('\t');
            sw.Write(ent.ToString("F3"));
            sw.Write('\n');
        }
        sw.Flush(); sw.Close();
    }
}
"@

if ($Mode -eq "strings") {
    $c = [Bin]::ScanStrings($Path, $MinLen, $Out)
    Write-Host "Strings found: $c -> $Out"
} elseif ($Mode -eq "entropy") {
    [Bin]::Entropy($Path, $Window, $Out)
    Write-Host "Entropy written -> $Out"
}
