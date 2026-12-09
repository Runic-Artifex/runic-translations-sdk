using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace RunicArtifex.Translations.Compiler;

// Deliberately separate from reduced runtime message carriers, which cannot
// represent local formatting, option types or key identity.
internal sealed record Ramf2ValueV5(string Kind, string Value, string? Canonical = null);
internal sealed record Ramf2OptionV5(string Name, Ramf2ValueV5 Value);
internal sealed record Ramf2AnnotationV5(string Name, Ramf2ValueV5? Value);
// ValueType describes the resolved underlying carrier. Function/options describe
// its presentation and may be inherited or replaced without changing that carrier.
internal sealed record Ramf2ExpressionV5(Ramf2ValueV5 Operand, string ValueType, string? Function,
    IReadOnlyList<Ramf2OptionV5> Options, IReadOnlyList<Ramf2AnnotationV5> Annotations);
internal sealed record Ramf2DeclarationV5(string Kind, string Name, Ramf2ExpressionV5 Expression);
internal sealed record Ramf2InputV5(string Name, string Type);
internal sealed record Ramf2SelectorV5(Ramf2ValueV5 Value, string Type, string Function);
internal sealed record Ramf2KeyV5(string Kind, string? Value = null, string? Canonical = null);
internal abstract record Ramf2NodeV5;
internal sealed record Ramf2TextV5(string Value) : Ramf2NodeV5;
internal sealed record Ramf2ExpressionNodeV5(Ramf2ExpressionV5 Expression) : Ramf2NodeV5;
// Markup events retain closing annotations too. Balanced-inline lowering belongs
// to the future backend adapter; no event is silently erased here.
internal sealed record Ramf2MarkupV5(string Name, string MarkupKind,
    IReadOnlyList<Ramf2OptionV5> Options, IReadOnlyList<Ramf2AnnotationV5> Annotations) : Ramf2NodeV5;
internal sealed record Ramf2VariantV5(IReadOnlyList<Ramf2KeyV5> Keys, IReadOnlyList<Ramf2NodeV5> Nodes);
internal sealed record Ramf2MessageV5(Mf2SyntaxDocument Syntax, IReadOnlyList<Ramf2InputV5> Inputs,
    IReadOnlyList<Ramf2DeclarationV5> Declarations, IReadOnlyList<Ramf2SelectorV5> Selectors,
    IReadOnlyList<Ramf2VariantV5> Variants);
internal sealed record Ramf2SemanticResultV5(Ramf2MessageV5? Message, IReadOnlyList<TranslationDiagnostic> Diagnostics)
{
    internal bool Success => Message is not null;
}

internal static class Ramf2MessageJsonV5
{
    // This is the normalized-AST boundary, not locale artifact emission.
    internal static string Serialize(Ramf2MessageV5 message, bool indented = true) => Serialize(message, indented, Ramf2ProjectV5.Profile);

    // The AST in a release's spelling: its profile, and its function, option, annotation and markup names through name
    // (TranslationCatalogFormats.FormerName for a release from before the Runic Artifex rename).
    internal static string Serialize(Ramf2MessageV5 message, string profile, Func<string, string> name) =>
        Serialize(Respell(message, name), indented: true, profile);

    private static Ramf2MessageV5 Respell(Ramf2MessageV5 message, Func<string, string> name)
    {
        Ramf2OptionV5 Option(Ramf2OptionV5 option) => option with { Name = name(option.Name) };
        Ramf2AnnotationV5 Annotation(Ramf2AnnotationV5 annotation) => annotation with { Name = name(annotation.Name) };
        Ramf2ExpressionV5 Expression(Ramf2ExpressionV5 expression) => expression with
        {
            Function = expression.Function is null ? null : name(expression.Function),
            Options = expression.Options.Select(Option).ToArray(), Annotations = expression.Annotations.Select(Annotation).ToArray(),
        };
        Ramf2NodeV5 Node(Ramf2NodeV5 node) => node switch
        {
            Ramf2ExpressionNodeV5 expression => expression with { Expression = Expression(expression.Expression) },
            Ramf2MarkupV5 markup => markup with { Name = name(markup.Name), Options = markup.Options.Select(Option).ToArray(), Annotations = markup.Annotations.Select(Annotation).ToArray() },
            _ => node,
        };
        return message with
        {
            Declarations = message.Declarations.Select(declaration => declaration with { Expression = Expression(declaration.Expression) }).ToArray(),
            Selectors = message.Selectors.Select(selector => selector with { Function = name(selector.Function) }).ToArray(),
            Variants = message.Variants.Select(variant => variant with { Nodes = variant.Nodes.Select(Node).ToArray() }).ToArray(),
        };
    }

    private static string Serialize(Ramf2MessageV5 message, bool indented, string profile)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = indented }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("astVersion", 5);
            writer.WriteString("profile", profile);
            writer.WriteStartArray("inputs");
            foreach (var input in message.Inputs)
            { writer.WriteStartObject(); writer.WriteString("name", input.Name); writer.WriteString("type", input.Type); writer.WriteEndObject(); }
            writer.WriteEndArray();
            writer.WriteStartArray("declarations");
            foreach (var declaration in message.Declarations)
            {
                writer.WriteStartObject(); writer.WriteString("kind", declaration.Kind); writer.WriteString("name", declaration.Name);
                writer.WritePropertyName("expression"); Expression(writer, declaration.Expression); writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("selectors");
            foreach (var selector in message.Selectors)
            {
                writer.WriteStartObject(); writer.WritePropertyName("value"); Value(writer, selector.Value);
                writer.WriteString("type", selector.Type); writer.WriteString("function", selector.Function); writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("variants");
            foreach (var variant in message.Variants)
            {
                writer.WriteStartObject(); writer.WriteStartArray("keys");
                foreach (var key in variant.Keys)
                {
                    writer.WriteStartObject(); writer.WriteString("kind", key.Kind);
                    if (key.Value is not null) writer.WriteString("value", key.Value);
                    if (key.Canonical is not null) writer.WriteString("canonical", key.Canonical);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteStartArray("nodes");
                foreach (var node in variant.Nodes)
                {
                    writer.WriteStartObject();
                    switch (node)
                    {
                        case Ramf2TextV5 text: writer.WriteString("kind", "text"); writer.WriteString("value", text.Value); break;
                        case Ramf2ExpressionNodeV5 expression:
                            writer.WriteString("kind", "expression"); writer.WritePropertyName("expression"); Expression(writer, expression.Expression); break;
                        case Ramf2MarkupV5 markup:
                            writer.WriteString("kind", "markup"); writer.WriteString("name", markup.Name); writer.WriteString("markupKind", markup.MarkupKind);
                            Properties(writer, markup.Options, markup.Annotations); break;
                        default: throw new InvalidOperationException("Unknown v5 message node.");
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void Expression(Utf8JsonWriter writer, Ramf2ExpressionV5 expression)
    {
        writer.WriteStartObject(); writer.WritePropertyName("operand"); Value(writer, expression.Operand);
        writer.WriteString("valueType", expression.ValueType);
        if (expression.Function is not null) writer.WriteString("function", expression.Function);
        Properties(writer, expression.Options, expression.Annotations); writer.WriteEndObject();
    }
    private static void Properties(Utf8JsonWriter writer, IReadOnlyList<Ramf2OptionV5> options, IReadOnlyList<Ramf2AnnotationV5> annotations)
    {
        writer.WriteStartArray("options");
        foreach (var option in options)
        { writer.WriteStartObject(); writer.WriteString("name", option.Name); writer.WritePropertyName("value"); Value(writer, option.Value); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteStartArray("annotations");
        foreach (var annotation in annotations)
        {
            writer.WriteStartObject(); writer.WriteString("name", annotation.Name);
            if (annotation.Value is not null) { writer.WritePropertyName("value"); Value(writer, annotation.Value); }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static void Value(Utf8JsonWriter writer, Ramf2ValueV5 value)
    {
        writer.WriteStartObject(); writer.WriteString("kind", value.Kind); writer.WriteString("value", value.Value);
        if (value.Canonical is not null) writer.WriteString("canonical", value.Canonical);
        writer.WriteEndObject();
    }
}
