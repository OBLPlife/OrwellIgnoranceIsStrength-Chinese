using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using TMPro;
using UnityEngine;

// Runs the same managed geometry and cue selection code, without creating Unity scene objects.
internal static class RuntimeChecks
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    private static int Main(string[] args)
    {
        if (args.Length != 3) return 2;
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object unused, ResolveEventArgs request) {
            string name = new AssemblyName(request.Name).Name + ".dll";
            foreach (var dir in new[] { args[0], args[1] })
            {
                var file = Path.Combine(dir, name);
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        try
        {
            CheckGeometry();
            int cues = CheckCues(args[2]);
            Console.WriteLine("Geometry: wrapped line endings, one glyph, page and visibility limits. Subtitle boundaries and backwards seeks: " + cues + " cues.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Require(bool ok, string item)
    {
        if (!ok) throw new Exception("Check failed: " + item);
    }

    private static void Field(TMP_Text text, string name, object value)
    {
        typeof(TMP_Text).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(text, value);
    }

    private static void CheckGeometry()
    {
        var text = (TMP_Text)FormatterServices.GetUninitializedObject(typeof(TextMeshProUGUI));
        var info = (TMP_TextInfo)FormatterServices.GetUninitializedObject(typeof(TMP_TextInfo));
        info.characterCount = 5;
        info.characterInfo = new TMP_CharacterInfo[5];
        for (int i = 0; i < 5; i++)
        {
            int line = i / 2;
            float x = 10 * (i % 2), y = -20 * line;
            info.characterInfo[i] = new TMP_CharacterInfo { character = "甲乙丙丁戊"[i], isVisible = true,
                lineNumber = (short)line, pageNumber = (short)(i == 4 ? 1 : 0),
                origin = x, xAdvance = x + 10, bottomLeft = new Vector3(x, y), topRight = new Vector3(x + 9, y + 15),
                descender = y, ascender = y + 15 };
        }
        Field(text, "m_textInfo", info);
        Field(text, "m_maxVisibleCharacters", 5);
        Field(text, "m_maxVisibleLines", 3);
        var next = typeof(OrwellZH.EvidenceLayout).GetMethod("NextLine", PrivateStatic);
        var request = new object[] { text, 5, 0, new Rect() };
        Require((bool)next.Invoke(null, request) && ((Rect)request[3]).xMax == 20 && (int)request[2] == 2, "last glyph on first line");
        Require((bool)next.Invoke(null, request) && ((Rect)request[3]).yMin == -20 && ((Rect)request[3]).xMax == 20, "second line");
        Require((bool)next.Invoke(null, request) && ((Rect)request[3]).width == 10, "one-glyph final line");
        Require(!(bool)next.Invoke(null, request), "end of link");
        Field(text, "m_overflowMode", TextOverflowModes.Page);
        Field(text, "m_pageToDisplay", 2);
        request[2] = 0;
        Require((bool)next.Invoke(null, request) && ((Rect)request[3]).yMin == -40, "page filter");
        Field(text, "m_maxVisibleCharacters", 4);
        request[2] = 0;
        Require(!(bool)next.Invoke(null, request), "hidden characters");
    }

    private sealed class Example { public double Start, End; public string Text; }

    private static int CheckCues(string path)
    {
        var owner = typeof(OrwellZH.CaptionPlayer);
        var cue = owner.GetNestedType("Cue", BindingFlags.NonPublic);
        var listType = typeof(List<>).MakeGenericType(cue);
        var at = owner.GetMethod("At", PrivateStatic);
        var decode = owner.GetMethod("Decode", PrivateStatic);
        var reference = new Dictionary<string, List<Example>>();
        var actual = new Dictionary<string, IList>();
        int count = 0;
        using (var file = File.OpenText(path))
        {
            Require(file.ReadLine() == "clip\tstart\tend\tzh", "TSV header");
            string row;
            while ((row = file.ReadLine()) != null)
            {
                var c = row.Split('\t');
                var exp = new Example { Start = double.Parse(c[1], CultureInfo.InvariantCulture),
                    End = double.Parse(c[2], CultureInfo.InvariantCulture), Text = (string)decode.Invoke(null, new object[] { c[3] }) };
                if (!reference.ContainsKey(c[0]))
                {
                    reference.Add(c[0], new List<Example>());
                    actual.Add(c[0], (IList)Activator.CreateInstance(listType));
                }
                var item = Activator.CreateInstance(cue);
                cue.GetField("Start").SetValue(item, exp.Start); cue.GetField("End").SetValue(item, exp.End);
                cue.GetField("Text").SetValue(item, exp.Text);
                actual[c[0]].Add(item); reference[c[0]].Add(exp); count++;
            }
        }
        foreach (var pair in reference)
        {
            var all = pair.Value;
            var target = actual[pair.Key];
            for (int i = all.Count - 1; i >= 0; i--)
            {
                var c = all[i];
                Require((string)at.Invoke(null, new object[] { target, c.Start }) == c.Text, "start");
                Require((string)at.Invoke(null, new object[] { target, (c.Start + c.End) / 2 }) == c.Text, "body");
                var after = (i + 1 < all.Count && all[i + 1].Start == c.End) ? all[i + 1].Text : string.Empty;
                Require((string)at.Invoke(null, new object[] { target, c.End }) == after, "end or boundary");
            }
        }
        Require(count > 0, "non-empty caption library");
        return count;
    }
}
