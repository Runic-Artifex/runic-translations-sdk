using System;
using System.ComponentModel;
using System.Reflection;
using TUnit.Core;
using DisplayNameAttribute = TUnit.Core.DisplayNameAttribute;

using RunicArtifex.Translations.Generated;

namespace RunicArtifex.Translations.Runtime.Tests;

// Runtime plumbing that only generated catalogs and the runtime itself call stays
// public, because generated code in application assemblies calls it, but stays
// out of completion lists.
internal sealed class EditorBrowsableTests
{
    private static readonly Type[] HiddenTypes =
    [
        typeof(TranslationsCompatibility),
        typeof(GeneratedCatalogSupport),
        typeof(CompiledRamf2Value),
        typeof(CompiledRamf2Option),
        typeof(CompiledRamf2Annotation),
        typeof(CompiledRamf2Expression),
        typeof(CompiledRamf2Input),
        typeof(CompiledRamf2Declaration),
        typeof(CompiledRamf2Selector),
        typeof(CompiledRamf2Key),
        typeof(CompiledRamf2Node),
        typeof(CompiledRamf2Variant),
        typeof(CompiledRamf2Message),
    ];

    private static readonly (Type Type, string Member)[] HiddenMembers =
    [
        (typeof(CompiledTextMessage), nameof(CompiledTextMessage.Ramf2V5)),
        (typeof(CompiledTextMessage), nameof(CompiledTextMessage.FromRamf2)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Fixed0)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Fixed1)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Fixed2)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Fixed3)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Fixed4)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Fixed5)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Fixed6)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Percent0)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Percent1)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Percent2)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Percent3)),
        (typeof(TextArgumentFormat), nameof(TextArgumentFormat.Percent4)),
    ];

    [Test, DisplayName("generated-code plumbing stays public but hidden from completion")]
    public void Hidden()
    {
        foreach (Type type in HiddenTypes)
        {
            Assert.True(type.IsPublic && IsHidden(type), $"{type.FullName} must stay public and carry [EditorBrowsable(Never)].");
            Assert.Equal("RunicArtifex.Translations.Generated", type.Namespace, type.Name + " must live in the generated-code namespace.");
        }
        // The retired pre-v5 formatter classes are internal.
        foreach (Type type in new[] { typeof(TextMessageSelector), typeof(TextRelativeTimeFormatter), typeof(TextPatternFormatter) })
            Assert.False(type.IsPublic, type.Name + " must be internal.");
        foreach ((Type type, string name) in HiddenMembers)
        {
            MemberInfo[] members = type.GetMember(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance);
            Assert.True(members.Length > 0, $"{type.Name}.{name} must stay public.");
            foreach (MemberInfo member in members)
                Assert.True(IsHidden(member), $"{type.Name}.{name} must carry [EditorBrowsable(Never)].");
        }
        // The formats an application chooses stay visible.
        Assert.False(IsHidden(typeof(TextArgumentFormat).GetField(nameof(TextArgumentFormat.Grouped))!), "TextArgumentFormat.Grouped must stay visible.");
    }

    private static bool IsHidden(MemberInfo member) =>
        member.GetCustomAttribute<EditorBrowsableAttribute>(false)?.State == EditorBrowsableState.Never;
}
