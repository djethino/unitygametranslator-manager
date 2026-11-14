using System.Text.RegularExpressions;

namespace UnityGameTranslator.Manager.Core.Extraction;

/// <summary>
/// THE SHAPES OF THE NAMES OUR READER OF THE CODE WRITES (`Namespace.Class::Method`, `static X.y of (…)`, `argument "a" of Y::z`), each a regular expression whose identifier characters are
/// those of <see cref="CodeNames"/>, the C# rule over the project's Unicode, and not the runtime's `\w`. Built once: the class of identifier characters is long.
/// </summary>
public static class CodeNamePatterns
{
    public static readonly Regex ReturnOfStringOp = new(@"^return of (System\.String::" + CodeNames.Id + "+)");
    public static readonly Regex StaticField = new(@"^static (" + CodeNames.TypeChar + @"+)\.(" + CodeNames.Id + "+)$");
    public static readonly Regex FieldOf = new(@"^(" + CodeNames.TypeChar + @"+)\.(" + CodeNames.Id + @"+) of \((.*)\)$");
    public static readonly Regex CallOf = new(@"^return of (" + CodeNames.TypeChar + @"+)::(" + CodeNames.Id + @"+)\(\) of \((.*)\)$");
    public static readonly Regex FieldOfThis = new(@"^(" + CodeNames.TypeChar + @"+)\.(" + CodeNames.Id + @"+) of \(this (.+)\)$");
    public static readonly Regex Identifier = new("["+ CodeNames.StartClass + "][" + CodeNames.PartClass + "]*");
    public static readonly Regex ArgumentInto = new(@"^argument ""(" + CodeNames.Id + @"+)"" of (TMPro\.TMP_Text::set_text|UnityEngine\.UI\.Text::set_text|System\.String::Format|System\.String::Concat|System\.String::Replace)$");
    public static readonly Regex ItemsOfField = new(@"^(?:items of \()?(" + CodeNames.TypeCharAngle + @"+\." + CodeNames.Id + @"+) of \(");
    public static readonly Regex StaticList = new(@"^static (" + CodeNames.TypeCharAngle + @"+)$");
    public static readonly Regex ReturnOfMember = new(@"^return of (" + CodeNames.TypeCharAngle + @"+::" + CodeNames.MemberChar + @"+)\(");
    public static readonly Regex OriginField = new(@"^(?:static )?(" + CodeNames.TypeCharAngle + @"+\." + CodeNames.Id + @"+)(?: of \(.*\))?$");
    public static readonly Regex StaticElement = new(@"static (" + CodeNames.TypeCharAngle + @"+)\)*$");
    public static readonly Regex ElementOfField = new(@"^element of \((?:items of \()?(" + CodeNames.TypeCharAngle + @"+\." + CodeNames.Id + @"+) of \(");
    public static readonly Regex ReturnOfMethod = new(@"^return of (" + CodeNames.TypeCharAngle + @"+::" + CodeNames.Id + @"+)\(");
    public static readonly Regex FieldOfObject = new(@"^(" + CodeNames.TypeChar + @"+)\.(" + CodeNames.Id + @"+) of \((.*)\)$");
    public static readonly Regex ArgumentOf = new(@"^argument ""(" + CodeNames.Id + @"+)"" of (" + CodeNames.TypeCharAngle + @"+::" + CodeNames.MemberChar + @"+)$");
    public static readonly Regex ReturnOfCall = new(@"^return of (" + CodeNames.TypeCharAngle + @"+)::(" + CodeNames.Id + @"+)\((?:…(?:@[0-9A-F]+)?)?\)(?: of \((.*)\))?$");
    public static readonly Regex NumberOrigin = new(@"^(?:new System\.(?:U?Int[0-9]+|Single|Double|Decimal)(?!" + CodeNames.Id + @")|int -?[0-9]+$|float |return of System\.(?:U?Int[0-9]+|Single|Double|Decimal)::ToString\()");
}
