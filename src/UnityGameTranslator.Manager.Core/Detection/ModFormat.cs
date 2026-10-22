using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using UnityGameTranslator.Common;
using UnityGameTranslator.Manager.Core.Diagnostics;

namespace UnityGameTranslator.Manager.Core.Detection;

/// <summary>
/// The format of translation file a mod assembly reads, read from the assembly itself: the constant
/// <c>TranslationFormat.Current</c> of the socle merged into it (common/TranslationFormat).
///
/// 🔴 **From the file, not from anything the mod writes** (2026-10-22). A key the mod wrote in the
/// game's config was the first answer, and it left the commonest moment unanswered: a mod installed
/// — by hand or by this tool — whose game has not been launched yet has written nothing, and was read
/// as an old one. The assembly is there from the moment it is installed.
///
/// ⚠ An assembly without the constant is a mod released before the rule: it reads the format 1
/// (<see cref="TranslationFormat.Unannounced"/>). Read into memory and released, as
/// <see cref="AssemblyShape.Read"/> does: a game's files must stay replaceable.
/// </summary>
public static class ModFormat
{
    private const string Namespace = "UnityGameTranslator.Common";
    private const string TypeName = nameof(TranslationFormat);
    private const string FieldName = nameof(TranslationFormat.Current);

    /// <summary>
    /// Remembered against the assembly's stamp (FileMemo): it is read whole, for every game, on
    /// every redraw of the list — and it changes only when the mod is installed or updated.
    /// </summary>
    public static int Of(string assemblyPath) => Formats.Get(assemblyPath, path =>
    {
        int? format = Int32Constant(path, Namespace, TypeName, FieldName);
        return format is >= 1 ? format.Value : TranslationFormat.Unannounced;
    });

    private static readonly FileMemo<int> Formats = new();

    /// <summary>
    /// The value of a 32-bit constant field of a type in an assembly, or null when the assembly does
    /// not hold it (or cannot be read — said).
    /// </summary>
    public static int? Int32Constant(string assemblyPath, string ns, string typeName, string fieldName)
    {
        try
        {
            var bytes = File.ReadAllBytes(assemblyPath);
            using var pe = new PEReader(ImmutableArray.Create(bytes));
            if (!pe.HasMetadata) return null;
            var r = pe.GetMetadataReader();

            foreach (var handle in r.TypeDefinitions)
            {
                var type = r.GetTypeDefinition(handle);
                if (!r.StringComparer.Equals(type.Name, typeName) || !r.StringComparer.Equals(type.Namespace, ns))
                    continue;

                foreach (var fieldHandle in type.GetFields())
                {
                    var field = r.GetFieldDefinition(fieldHandle);
                    if (!r.StringComparer.Equals(field.Name, fieldName)) continue;
                    var constantHandle = field.GetDefaultValue();
                    if (constantHandle.IsNil) continue;
                    var constant = r.GetConstant(constantHandle);
                    if (constant.TypeCode != ConstantTypeCode.Int32) continue;
                    return r.GetBlobReader(constant.Value).ReadInt32();
                }
            }

            return null;
        }
        catch (Exception ex) when (Reading.Failed(ex))
        {
            // Unreadable: no answer — the caller takes the format every mod reads.
            Faults.Say("ModFormat.Int32Constant", ex, Sanitize.Path(assemblyPath));
            return null;
        }
    }
}
