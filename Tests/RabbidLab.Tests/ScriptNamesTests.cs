using System.Text.RegularExpressions;

namespace RabbidLab.Tests;

public sealed partial class ScriptNamesTests
{
    // what browsers and CSS bring along
    private static readonly HashSet<string> BuiltIn =
    [
        .. """
            if for while switch catch function return typeof await async of in do else void delete throw super import
            fetch setTimeout clearTimeout setInterval clearInterval requestAnimationFrame cancelAnimationFrame
            isNaN parseInt parseFloat encodeURIComponent decodeURIComponent getComputedStyle getSelection matchMedia
            queueMicrotask structuredClone atob btoa addEventListener removeEventListener scrollTo
            String Number Boolean Array Object Date Map Set WeakMap WeakSet Promise RegExp Error TypeError Symbol Proxy
            URL URLSearchParams Blob File FormData FileReader Image Event CustomEvent MouseEvent KeyboardEvent DOMRect
            EventSource BroadcastChannel AbortController ResizeObserver MutationObserver IntersectionObserver
            BigInt CSSStyleSheet Option Request Response Headers XMLHttpRequest XMLSerializer DOMParser TextEncoder TextDecoder Uint8Array
            not is has where calc url var blur rgb rgba hsl minmax translate translateX translateY scaleY rotate
            """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
    ];

    [Fact]
    public void Scripts_only_call_functions_that_are_there()
    {
        var folder = Path.Combine(ReleaseKeyTests.Root(), "Src", "RabbidLab.Server", "wwwroot", "Assets");
        var missing = new List<string>();
        foreach (var file in Directory.GetFiles(folder, "*.js"))
        {
            var script = Comments().Replace(File.ReadAllText(file), "$1");
            var names = FindNames(script);
            var called = Calls().Matches(script).Select(call => call.Groups[1].Value).Distinct();
            missing.AddRange(called
                .Where(name => !BuiltIn.Contains(name) && !names.Contains(name))
                .Select(name => $"{Path.GetFileName(file)}: {name}()"));
        }

        Assert.Equal("", string.Join(", ", missing));
    }

    private static HashSet<string> FindNames(string script)
    {
        var names = Names().Matches(script).Select(match => match.Groups[1].Value).ToHashSet();
        var lists = Lists().Matches(script).Select(match => match.Groups[1].Value + " " + match.Groups[2].Value);
        names.UnionWith(lists.SelectMany(list => Words().Matches(list)).Select(word => word.Value));
        return names;
    }

    [GeneratedRegex(@"/\*[\s\S]*?\*/|(^|[\s;{}(,])//[^\n]*")]
    private static partial Regex Comments();

    [GeneratedRegex("""(?<![\w$.'"#])(?<!\w-)([A-Za-z_$][\w$]*)(?<!_)\(""")]
    private static partial Regex Calls();

    // function x, const x, get x, , x =, x => and methods
    [GeneratedRegex(@"(?:\b(?:function\s*\*?|const|let|var|class|get)\s+|,\s*(?=[\w$]+\s*=)|(?=[\w$]+\s*=>)|^\s*(?:async\s+)?(?=[\w$]+\([^)]*\)\s*\{))([\w$]+)",
        RegexOptions.Multiline)]
    private static partial Regex Names();

    // { a, b } = and (a, b) =>
    [GeneratedRegex(@"[{\[]([^{}\[\]]*)[}\]]\s*=|\(([^()]*(?:\([^()]*\)[^()]*)*)\)\s*(?:=>|\{)")]
    private static partial Regex Lists();

    [GeneratedRegex(@"[\w$]+")]
    private static partial Regex Words();
}
