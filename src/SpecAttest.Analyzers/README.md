# SpecAttest.Analyzers

Use this C# analyzer alongside SpecAttest.Annotations. Include a single catalog containing one exact requirement ID per line. Blank lines and whole lines starting with `#` are ignored.

```xml
<ItemGroup>
  <AdditionalFiles Include="specattest.requirements.txt" />
</ItemGroup>
```

Diagnostics apply to explicit implementation and verification links in handwritten code.

| Warning | Resolution |
|---|---|
| SAT001 | Supply a nonempty ID without surrounding whitespace. |
| SAT002 | Keep one implementation link or one verification link per proof kind for each requirement on a symbol. |
| SAT003 | Use a declared member of `SpecAttest.ProofKind`. |
| SAT004 | Supply exactly one readable, nonempty catalog. This warning appears once per annotated compilation. |
| SAT005 | Check the spelling and case of the ID against the catalog. |

For a build gate, append `SAT001;SAT002;SAT003;SAT004;SAT005` to `WarningsAsErrors`. The catalog controls which IDs a build can reference. A valid link records intent. Collect execution results separately before attesting to behavior.
