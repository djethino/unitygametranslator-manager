# GameFiles — what comes from elsewhere, and what is a fact of Unity

`ClassShapes`, `BuiltinTypes` and `ManagedTypes` say what Unity writes of a class of a game. Two kinds of
statement are made there, and they are kept apart.

## 1. Rules of Unity's serialization — facts of the engine

Each rule is written from what the engine does, with where it was learned, and each is held by a check on a
class built for it (`ClassShapesChecks`, on this repository's own check assembly standing in for a game's).

| rule | source | check |
|---|---|---|
| a field is serialized when it is public, or has `[SerializeField]` / `[SerializeReference]`, and is not static, const, readonly or `[NonSerialized]` | Unity manual, *Serialization rules* (https://docs.unity3d.com/Manual/script-serialization-rules.html, read 2026-11-13) | `public and [SerializeField] fields…`, `not serialized: private, static…` |
| serializable field types: primitives, enums of 32 bits or less, built-in types, `[Serializable]` structs and classes, references to `UnityEngine.Object`, arrays and `List<T>` of these | same page | the same checks; `a 64-bit enum` |
| no multidimensional array, no jagged array, no collection directly in a collection | same page | `rank above one, a list of lists` |
| a class or struct needs `[Serializable]` (it is not inherited); an abstract type or an interface is not serialized | same page for the first; the second observed on the test set (below) | `an abstract type, an interface and a class with no [Serializable]…` |
| a field of its own declaring type is not serialized, unless it is a `[SerializeReference]` | not in the manual; observed: the prototype's inventory found every UI Toolkit screen of a Mono game unreadable until the second half was put back (analyse/smart-lecture-du-jeu.md §1.1) | `a field of its own declaring type…` and the `self` field |
| the registry of `[SerializeReference]` objects is written once, after the last field | observed on the test set (same note) | `a [SerializeReference] ends the object with the registry…` |
| nesting depth: ten levels from Unity 2020.1.4 (and 2019.4.9), seven before | not in the manual; AssetsTools.NET's `GetSerializationLimit`, confirmed by the end of every object read on 11 Mono games (Unity 2018.4 to 6000.5) | `nested classes are cut at the engine's depth limit` |
| a field of a generic class is serialized from Unity 2020.1 | Unity 2020.1 release notes, as AssetsTools.NET cites them | `a field of a generic class is serialized from 2020` |
| a reference's id is an `int` before Unity 2021.2 and a `long` from it | AssetsTools.NET; confirmed by objects with `[SerializeReference]` read to their last byte | `a reference's id is a long from Unity 2021.2` |
| types of `mscorlib`, `System`, `netstandard`… are not serialized (a `Dictionary` is not) | the manual says dictionaries are not (before its own serialization of them, recent versions); the list of assemblies is AssetsTools.NET's | `not serialized: … a map` |

⚠ **A rule this list lacks shows as a refused object, never as a wrong reading**: the end of every object must
fall where its layout ends (`ObjectWalker`). Known: Unity 6000.x serializes a `Dictionary` marked
`[SerializeField]` (manual, Unity 6.6); this reader does not, so an object holding one is refused and named.

## 2. Taken from AssetsTools.NET — a work derived from MIT code

`BuiltinTypes.cs` holds the layouts of the types Unity serializes itself, with the variants each has by Unity
version: Gradient, AnimationCurve and its Keyframe, GUIStyle and GUIStyleState, RectOffset, PropertyName, the
small structs (Rect, Bounds, BoundsInt, Vector2Int, Vector3Int, Color32, LayerMask, SphericalHarmonicsL2), and the
Unity version each variant starts at. They are the tables of `CommonMonoTemplateHelper`; the list of rules above
marked "AssetsTools.NET" is read from `MonoCecilTempGenerator`.

- Repository: https://github.com/nesrak1/AssetsTools.NET
- Read: `AssetTools.NET/Extra/MonoDeserializer/CommonMonoTemplateHelper.cs` and
  `AssetsTools.NET.MonoCecil/MonoCecilTempGenerator.cs`, both as of commit
  `b3edace27ddd9a8429c813bd681cb98fcd78ad0b` (2026-01-11), read on 2026-11-13.
- Licence: MIT. "Copyright (c) 2020 nesrak1" (the repository's `LICENSE`). Its notice is reproduced in
  `THIRD_PARTY_LICENSES.md` of the Manager.
- **Nothing is copied but these tables** and the version thresholds: no code is vendored, and AssetsTools.NET
  is not a dependency of the Manager.
- Where the notice travels: MIT asks that it accompany copies and substantial portions. The Manager ships
  `THIRD_PARTY_LICENSES.md` beside every binary it releases (`prepare-release.ps1`, the `$documents` list), and
  that file now carries this notice — the text of the repository's `LICENSE`, reproduced as it is (an earlier
  draft of it had been written from memory and differed; replaced 2026-11-13 by the file's own text).

**Changed from AssetsTools.NET** (each held by a check, `ClassShapesChecks`):
- a field of a multidimensional array is not serialized (its generator writes it as a single field and reads every
  later field twelve bytes off — the prototype's correction of 2026-10-26);
- a `[SerializeReference]` field of its own declaring type IS serialized (its generator drops it);
- the registry of references is written once, after the last field (its generator adds one per class of the hierarchy);
- a class with no field to serialize holds no byte (a type tree a file kept writes it with size 0 or -1);
- `RenderingLayerMask` is known (it is not in its tables);
- a type this table does not know for the game's version REFUSES the object, where its generator reads whatever it can.

`RenderingLayerMask` is not from there: it was met in a Unity 6 game of the test set. It is four bytes like
`LayerMask`, and a wrong guess would show as an object refused.

## 3. Generated, or to be

The dump the socle already generates its layouts from (`common/tools/generate-object-layouts.py`, the AssetRipper/Tpk
type tree, dated) holds ONE layout of `Rectf`, `AABB`, `BitField`, `ColorRGBA`, `Vector2f`, `Vector3f`,
`int2_storage`, `int3_storage` and `SphericalHarmonicsL2` — all in agreement with the table here (compared once, on
2026-11-13, by a script outside the repository). It holds none of `RectOffset`, `GUIStyle`, `GUIStyleState`,
`BoundsInt`, `PropertyName`, and several layouts under one name for `Gradient`, `AnimationCurve` and `Keyframe`.
So the tables of this file cannot yet be generated, only the nine that agree; generating them is the way to drop this
file for those types, and the day the dump covers the others, for all.

## Behaviours reproduced from other programs (nothing copied) — 2026-11-14

| what | where | source | held by |
|---|---|---|---|
| the path a JSON string is given (`items[3].name`, `['a b']` for a name holding a space, a dot, a bracket or a quote) | `TextTables.JsonTexts` | the form Newtonsoft.Json writes for a token's path, which the prototype's units were named with; the list of characters that force the bracket form is recalled, not read from its source | the prototype's units on 9 games (sources and units identical); the bracket form only by a check built by hand |
| JSON read with comments and a comma before a closing bracket accepted | `TextTables.JsonTexts` | Newtonsoft's reader is lenient this far; System.Text.Json is asked to be the same. NOT reproduced: single-quoted strings, unquoted names, dates read as dates | same 9 games; no game tested uses them |
| the order a game's files are met in | `GameFileOrder` | the order Windows gives `Directory.EnumerateFiles` (what the prototype's questions were made from), written down so that it holds on every system | the prototype's sources, in order, on 9 games |
| which characters can separate the columns of a table | `TextTables.TableRows` | the prototype's rule (RFC 4180 quoting; the separator is what most lines share outside quotes); characters classed by the runtime's Unicode data (15 on .NET 8), the prototype's by the mod's (18) | the prototype's units on 9 games |
