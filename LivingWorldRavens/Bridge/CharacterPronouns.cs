using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LwcRavens;

public sealed class CharacterPronouns
{
    private static readonly Regex Token = new(
        @"\{(Subject|subject|Object|object|Possessive|possessive|mine|reflexive|be|was|have)\}",
        RegexOptions.CultureInvariant);
    private static readonly CharacterPronouns He = new("he", "him", "his", "his", "himself", "is", "was", "has");
    private static readonly CharacterPronouns She = new("she", "her", "her", "hers", "herself", "is", "was", "has");
    private static readonly CharacterPronouns They = new("they", "them", "their", "theirs", "themself", "are", "were", "have");

    private readonly string subject, objectForm, possessive, independentPossessive, reflexive, be, was, have;

    private CharacterPronouns(string subject, string objectForm, string possessive, string independentPossessive,
        string reflexive, string be, string was, string have)
    {
        this.subject = subject;
        this.objectForm = objectForm;
        this.possessive = possessive;
        this.independentPossessive = independentPossessive;
        this.reflexive = reflexive;
        this.be = be;
        this.was = was;
        this.have = have;
    }

    public static CharacterPronouns Choose(int? bodyModel, string? preference = null)
    {
        return preference switch
        {
            "he" => He,
            "she" => She,
            "they" => They,
            _ => bodyModel switch { 0 => He, 1 => She, _ => They }
        };
    }

    public static bool HasTokens(string template) => template.IndexOf('{') >= 0 && Token.IsMatch(template);

    public static IReadOnlyDictionary<string, string> ParseOverrides(string setting)
    {
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in setting.Split(';'))
        {
            int split = pair.LastIndexOf('=');
            if (split < 1) continue;
            string name = pair.Substring(0, split).Trim();
            string value = pair.Substring(split + 1).Trim().ToLowerInvariant();
            if (name.Length > 0 && value is "he" or "she" or "they")
                overrides[name] = value;
        }
        return overrides;
    }

    public string Render(string template)
    {
        return Token.Replace(template, match =>
        {
            string written = match.Groups[1].Value;
            string word = written.ToLowerInvariant() switch
            {
                "subject" => subject,
                "object" => objectForm,
                "possessive" => possessive,
                "mine" => independentPossessive,
                "reflexive" => reflexive,
                "be" => be,
                "was" => was,
                "have" => have,
                _ => match.Value
            };
            return char.IsUpper(written[0]) ? char.ToUpperInvariant(word[0]) + word.Substring(1) : word;
        });
    }
}
