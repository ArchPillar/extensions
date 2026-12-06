namespace ArchPillar.Extensions.Mapper;

/// <summary>
/// Controls what in-memory mapping does when a nested source, a collection, or a link in a
/// member chain (<c>src.Customer!.Name</c>) is <see langword="null"/>. In both modes a
/// <see langword="null"/> never lands in a destination property declared non-nullable: a
/// collection becomes empty under <see cref="Lenient"/>, and anything else throws an
/// <see cref="InvalidOperationException"/> naming the mapper and the member.
/// LINQ projection is unaffected: the database propagates <see langword="null"/> through
/// navigations itself and never yields a <see langword="null"/> collection navigation.
/// </summary>
public enum NullHandling
{
    /// <summary>
    /// Behaves like EF Core. A <see langword="null"/> nested object or member-chain link
    /// maps to <see langword="null"/> where the destination allows it, and a
    /// <see langword="null"/> source collection maps to an empty collection when the
    /// destination is declared non-nullable. This is the default.
    /// </summary>
    Lenient,

    /// <summary>
    /// Treats nullable reference type annotations as a contract. A <see langword="null"/>
    /// nested source, collection or member-chain link that is declared non-nullable throws,
    /// and so does a <see langword="null"/> collection mapped into a destination declared
    /// non-nullable. A <see langword="null"/> where both sides allow it still maps to
    /// <see langword="null"/>.
    /// </summary>
    Strict,
}
