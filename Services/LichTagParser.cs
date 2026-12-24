using System;
using System.Collections.Generic;
using System.Linq;
using Ironmantle.Models;

namespace Ironmantle.Services;

public sealed class LichTagParser
{
    private readonly List<LichTag> _pending = [];
    private readonly List<LichTag> _done = [];
    private string _carryover = string.Empty;

    public IReadOnlyList<LichTag> Parse(string text)
    {
        text = PrepareForParse(_carryover + text);
        _carryover = string.Empty;
        var index = 0;
        var tries = 0;

        while (index < text.Length)
        {
            tries++;
            if (tries > (text.Length * 2) + 8)
            {
                break;
            }

            if (text[index] == '<')
            {
                if (!HandleTagStart(ref index, text))
                {
                    break;
                }

                continue;
            }

            HandleTextNode(ref index, text);
        }

        var parsed = _done.ToArray();
        _done.Clear();
        return parsed;
    }

    public void Reset()
    {
        _pending.Clear();
        _done.Clear();
        _carryover = string.Empty;
    }

    private static string PrepareForParse(string text)
    {
        return text
            .Replace("<pushBold/>", "<b>", StringComparison.Ordinal)
            .Replace("<popBold/>", "</b>", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal);
    }

    private bool HandleTagStart(ref int index, string text)
    {
        var close = text.IndexOf('>', index);
        if (close < 0)
        {
            _carryover = text[index..];
            index = text.Length;
            return false;
        }

        var tagInfo = text[index..(close + 1)];
        index = close + 1;
        if (tagInfo.Length <= 2)
        {
            return true;
        }

        ParseTag(tagInfo[1..^1]);
        return true;
    }

    private void HandleTextNode(ref int index, string text)
    {
        var textContent = ConsumeToChar(ref index, text, '<', false);
        var tag = new LichTag(":text")
        {
            State = LichTagState.Closed,
            Text = textContent
        };
        AppendTag(tag);
    }

    private static string ConsumeToChar(ref int index, string text, char delimiter, bool inclusive)
    {
        var start = index;
        var close = text.IndexOf(delimiter, index);
        if (close >= 0)
        {
            index = inclusive ? close + 1 : close;
            return text[start..index];
        }

        index = text.Length;
        return text[start..];
    }

    private void AppendTag(LichTag tag)
    {
        if (tag.State == LichTagState.Closed)
        {
            if (_pending.Count == 0)
            {
                _done.Add(tag);
                return;
            }

            _pending[^1].Children.Add(tag);
            return;
        }

        _pending.Add(tag);
    }

    private void ParseTag(string tagInfo)
    {
        tagInfo = tagInfo.Trim();
        if (string.IsNullOrWhiteSpace(tagInfo))
        {
            return;
        }

        var isEndTag = tagInfo.StartsWith('/');
        if (isEndTag)
        {
            CloseTag(tagInfo[1..]);
            return;
        }

        var isSelfClosing = tagInfo.EndsWith('/');
        if (isSelfClosing)
        {
            tagInfo = tagInfo[..^1].TrimEnd();
        }

        var parts = SplitTag(tagInfo);
        switch (parts.rawName)
        {
            case "pushStream":
                OpenTag(parts);
                return;

            case "popStream":
                CloseTag("stream");
                return;
        }

        if (isSelfClosing)
        {
            AppendClosedTag(parts);
            return;
        }

        OpenTag(parts);
    }

    private void OpenTag(string tagInfo)
    {
        var parts = SplitTag(tagInfo);
        OpenTag(parts);
    }

    private void OpenTag((string name, string rawName, string attrs) parts)
    {
        var tagName = parts.name;
        var tag = new LichTag(tagName, parts.rawName);
        if (!string.IsNullOrEmpty(parts.attrs))
        {
            foreach (var pair in ParseAttributes(parts.attrs))
            {
                tag.Attrs[pair.Key] = pair.Value;
            }
        }

        AppendTag(tag);
    }

    private void CloseTag(string tagInfo)
    {
        var parts = SplitTag(tagInfo);
        var tagName = NormalizeTagName(parts.name);

        if (_pending.Count > 0 && _pending[^1].Name == tagName)
        {
            var doneTag = _pending[^1];
            doneTag.State = LichTagState.Closed;
            _pending.RemoveAt(_pending.Count - 1);

            if (_pending.Count == 0)
            {
                _done.Add(doneTag);
            }
            else
            {
                _pending[^1].Children.Add(doneTag);
            }

            return;
        }

        var closedTag = new LichTag(tagName, parts.rawName)
        {
            State = LichTagState.Closed
        };

        if (!string.IsNullOrEmpty(parts.attrs))
        {
            foreach (var pair in ParseAttributes(parts.attrs))
            {
                closedTag.Attrs[pair.Key] = pair.Value;
            }
        }

        AppendTag(closedTag);
    }

    private void AppendClosedTag((string name, string rawName, string attrs) parts)
    {
        var closedTag = new LichTag(parts.name, parts.rawName)
        {
            State = LichTagState.Closed
        };

        if (!string.IsNullOrEmpty(parts.attrs))
        {
            foreach (var pair in ParseAttributes(parts.attrs))
            {
                closedTag.Attrs[pair.Key] = pair.Value;
            }
        }

        AppendTag(closedTag);
    }

    private static (string name, string rawName, string attrs) SplitTag(string tagInfo)
    {
        var firstSpace = tagInfo.IndexOf(' ');
        if (firstSpace < 0)
        {
            return (NormalizeTagName(tagInfo), tagInfo, string.Empty);
        }

        var rawName = tagInfo[..firstSpace];
        return (
            NormalizeTagName(rawName),
            rawName,
            tagInfo[(firstSpace + 1)..]
        );
    }

    private static string NormalizeTagName(string name)
    {
        return name switch
        {
            "pushStream" or "popStream" => "stream",
            "pushBold" or "popBold" => "b",
            _ => name
        };
    }

    private static Dictionary<string, string> ParseAttributes(string contents)
    {
        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var key = string.Empty;
        var value = string.Empty;
        var quote = '\0';
        var mode = AttributeParseMode.Idle;

        foreach (var ch in contents)
        {
            switch (ch)
            {
                case ' ':
                    if (mode == AttributeParseMode.InValue)
                    {
                        value += ch;
                    }
                    else if (mode == AttributeParseMode.InKey)
                    {
                        attrs[key] = "true";
                        key = string.Empty;
                        value = string.Empty;
                        mode = AttributeParseMode.Idle;
                    }
                    break;

                case '=':
                    if (mode == AttributeParseMode.InKey)
                    {
                        mode = AttributeParseMode.HasEquals;
                    }
                    else if (mode == AttributeParseMode.InValue)
                    {
                        value += ch;
                    }
                    break;

                case '\'':
                case '"':
                    if (mode == AttributeParseMode.HasEquals)
                    {
                        quote = ch;
                        mode = AttributeParseMode.InValue;
                    }
                    else if (mode == AttributeParseMode.InValue)
                    {
                        if (quote != ch)
                        {
                            value += ch;
                            break;
                        }

                        attrs[key] = value;
                        key = string.Empty;
                        value = string.Empty;
                        quote = '\0';
                        mode = AttributeParseMode.Idle;
                    }
                    break;

                default:
                    switch (mode)
                    {
                        case AttributeParseMode.InValue:
                            value += ch;
                            break;
                        case AttributeParseMode.InKey:
                            key += ch;
                            break;
                        case AttributeParseMode.Idle:
                            key += ch;
                            mode = AttributeParseMode.InKey;
                            break;
                    }
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(key) && !attrs.ContainsKey(key))
        {
            attrs[key] = string.IsNullOrWhiteSpace(value) ? "true" : value;
        }

        return attrs;
    }

    private enum AttributeParseMode
    {
        Idle,
        InKey,
        HasEquals,
        InValue
    }
}
