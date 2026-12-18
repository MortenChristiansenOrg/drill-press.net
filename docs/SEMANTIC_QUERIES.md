# Bound expressions and executable scopes

The following APIs extend the existing query model. Results belong to an evaluated
compilation context; an equal source span in another framework is not the same
semantic fact. Queries remain lazy and cached per analysis. Framework and naming
policies remain in consumer rules.

```csharp
var calls = Code.Calls
    .To(configuredMembers)
    .WhereReceiver(receiver => receiver.TypeIsOrDerivesFrom(clientType))
    .WhereArgument("mode", argument => argument.IsExplicit
        && argument.Value?.IsConstant(modeType, expectedValue) == true);

var urls = calls.ArgumentsFor("url").SourceValues();
rules.Rule("URL001", "Use an approved route.").For(urls).Require(value => allowedRoute(value));
```

`CodeMember.WithSignature(new MethodSignature(...))` refines generic arity,
static shape, constructed type arguments, return type/ref kind and parameter ref
kinds. `WithParameters` continues to select parameter types. `To` retains
the actual selected method and rejects erroneous binding; it does not equate
overloads. Assembly qualification retains its existing meaning.

`CodeInvocation.Parameter(name)` returns a group even for an empty expanded
`params` parameter. `ArgumentsFor(name)` enumerates its values, and
`Argument(name)` returns the single `CodeArgument` bound to a parameter, including
an omitted default; it is null for unknown parameters and expanded params. `SourceIndex`
records source order independently of the parameter ordinal. Default arguments
have no editable expression or location; `SourceValues()` deliberately excludes
them. `WhereArgument` uses **any** matching value; use the parameter group for
all/none tests. Array and collection `params` expansion retains each input.

`ReceiverKind`, `Receiver`, `IsConditional`, and `EvaluationInputs()` distinguish
instance receivers, normalized extension receivers and ordinary static calls.
An implicit `this` receiver exposes its `Type` but has `IsImplicit == true`, no
independent source expression, and default `TypeInfo`. Its `Syntax`/`Location`
anchor the call. Evaluation inputs retain source order and do not assert purity
or unconditional execution of conditional-access arguments.

`CodeExpression` exposes original and converted type information, bound symbol,
constant availability, conversion, declaration nullability, and raw operation.
Typed constant matching distinguishes enum types and constant null from absence.
`TypeIsAssignableTo` accepts identity/implicit reference conversions, excluding
boxing and user-defined conversions. Named/open descriptors match actual nominal
ancestors; `Of<T>()` additionally resolves non-nested constructed targets for
variance. The contextual symbol overload covers arbitrary exact target types.

```csharp
var tests = Code.TestMethods;
var owners = tests.ContainingTypes();
var branches = tests.Body(NestedFunctions.Exclude)
    .ControlFlowNodes(ControlFlowKinds.If | ControlFlowKinds.Loop
        | ControlFlowKinds.ConditionalExpression);
```

`WithAttribute` applies to every declaration kind and recognizes derived attribute classes against the configured
marker assembly; it does not restrict a consumer-defined derived attribute to
that assembly. It inspects declared attributes, not runtime inheritance from
base methods. `symbol.Attributes()` exposes `CodeAttribute` evidence;
`Matches(marker, includeDerived: false)` selects exact attribute classes.
`NamedArgument` distinguishes missing arguments from explicitly supplied
false/null/invalid constants. `ConstructorArgument` maps parameter names. The
SDK never runs attribute constructors or infers arbitrary property defaults.
`ContainingTypes` deduplicates partial declaring types within each context.

Body scopes include block and arrow roots, but omit no-body methods. Exclusion
prunes local functions, lambdas and anonymous methods. `NestedBodies()` selects
them independently; inclusion traverses their bodies without treating signature
defaults as outer executable code. Overlapping scope projections deduplicate
occurrences. `CodeNode.ContainingSymbol` exposes the actual executable owner.
Control-flow categories are explicit flags, not an evolving test-style policy.
Syntax selections include unreachable code; presence does not prove execution.

`CodeBody.Of(source, node, nested)` scopes the same body queries to any original syntax
node of that source, such as one statement or a loop body; a node from another tree is
rejected. `body.Sections()` splits a block body into `CodeSection`s at whitespace-only
lines between statements, as in a test's Arrange, Act and Assert. Comment lines do not
split a section, and blank lines inside a statement, comment or disabled code do not
count; an expression body has no sections. Sections keep the body's nested-function
policy for their `Calls()` and `Nodes<T>()`.

```csharp
var checks = tests.Body().NullChecks();
var nonNullReferences = checks.Where(check =>
    check.Domain == NullCheckDomain.Reference
    && check.IsKnownNotNullBeforeCheck
    && check.CheckedValueOrigin == NullableOrigin.Aware);
```

Null checks recognize null patterns, built-in equality in either order, and
framework nullable `HasValue` with Boolean negation/constant comparison. Custom
operators and same-named properties do not qualify. Parentheses/negation yield
one normalized occurrence, and nullable value presence remains a separate domain.

Roslyn can reset an operand's flow state during a pure null test. Raw
`CheckedValue.TypeInfo` remains unchanged compiler evidence. The lazy
`FlowStateBeforeCheck` probes the incoming state at a supported statement entry:
a direct if/return condition, single local initializer, or simple assignment.
It returns `None` for compound evaluation, loop conditions, arrow bodies and
other unsupported positions rather than substituting an earlier state. Disabled
nullable analysis likewise supplies no incoming state. See Roslyn's
[nullable flow rules](https://github.com/dotnet/roslyn/blob/main/docs/features/nullable-reference-types.md).

Roslyn also gives values from nullable-oblivious declarations, such as a library compiled
without nullable reference types, a not-null flow state. That state is no evidence, so
`CheckedValueOrigin` says where the value comes from: `Aware` when every source is a
language fact or an annotated declaration, `Oblivious` when any source is unannotated,
and `Unknown` when analysis couldn't follow every source.

`expression.NullableOrigins()` returns the same answer with its `Values` and
`Boundaries`. It looks through the expressions `ResultValues()` does and follows locals
and parameters to the assignments that can reach the read on the compiler's control flow
graph, including a parameter's value on entry. Calls, awaits (through `GetResult`),
properties, fields, indexers, array elements and operators are read from their declared
annotation; a type-pattern variable is aware. Writes by reference, `out`, compound
assignment, deconstruction, from a nested function, or to a `foreach`, `catch` or `var`
pattern variable stop with `UntrackedAssignment`. Assignments in a `try` reach its
handlers, and assignments in a `finally` add to what follows without replacing it.

```csharp
var origin = check.CheckedValue.NullableOrigins();
var unannotated = origin.Values.Where(value => value.Origin == NullableOrigin.Oblivious);
```

Neither annotations nor compiler flow establish runtime non-nullness in a program
violating its contracts. None of these queries authorizes deleting an expression,
getter evaluation or branch. Generated code follows the selected query root;
ordinary method/source roots exclude generated declarations from findings.

### Composing scoped invocation rules

Every source-element query accepts `InProject("Api")` or a glob such as
`InProject("Contoso.*")`, `InTestProjects()`, `InNonTestProjects()`,
`InFolder("Endpoints")`, `InFilesNamed("*Tests.cs")` and `InNamespace("Contoso.Api.**")`. Folder matching uses
whole physical path segments relative to each project, at any depth; it does not use
MSBuild `Link` folders. Loose-source rules can pass `sourceRoot` to `InFolder`, which
otherwise uses the invocation directory. Namespace `**` includes its root namespace.
`Named("HandleAsync").DeclaredInTypesDerivedFrom(baseType)` excludes the base itself;
`ContainingType?.IsOrDerivesFrom(baseType)` includes it. Open generic bases match
constructed ancestors. `Code.Types.ImplementingInterface(contract)` includes inherited
interfaces.

```csharp
var urls = Code.Calls
    .InProject("Api.Tests")
    .OnReceiverOfType<HttpClient>()
    .ToMethodsNamed("GetAsync", "PostAsync")
    .ArgumentsOfTypes([CodeType.Of<string>(), CodeType.Of<Uri>()], "url", "requestUri")
    .SourceValues();
```

Receivers include derived classes, both extension spellings, conditional calls and
calls inside lambdas. Argument selectors use bound parameters, not source positions.
`references.PassedAs("comparer").To(distinct)` follows a directly passed member through
parentheses and implicit built-in conversions; a member nested inside another
computation does not match. Each selected argument exposes its `Invocation`.

`member.WithParameters(...).OptionallyFollowedBy<StringComparison>()` describes two
exact overload signatures. Combine families with `Union`. Use
`WhereArgumentOrMissing("comparisonType", argument => argument.Is(StringComparison.Ordinal))`
when the parameterless family member should match. Omitted optional arguments retain
their effective compiler constant; `IsOmittedOr(value)` explicitly accepts omission
regardless of that default. None of these selections proves replacement equivalence.

`CodeBody.Calls(member, withArgument: "key", equalTo: property.Name)` uses typed
compiler constants (including `nameof`) and respects the body's nested-function policy.
Missing bodies contribute no scope. Attributes expose `ConstructorValue<T>(name)` and
`NamedValue<T>(name)` as optional typed constants, preserving missing values separately
from false/zero/null. Enum reads require enum identity; arrays are not scalar constants.
`FlagOrDefault(name, fallback)` requires an explicit fallback and never executes
attribute code or reads runtime property initializers.

`Union` retains one candidate per physical occurrence and evaluated source membership;
`Concat` preserves duplicates. An explicit equality comparer can override union identity.
`expressions.WithGroupsFrom(groups)` retains every expression with all matching groups.
`UniqueGroup` is null for zero or multiple matches, allowing the finding to remain while
a fix is withheld. Group selection never chooses the first match implicitly.

### Inspecting string construction

`expression.AsBuiltString()` exposes ordered `Parts` and decoded `LiteralParts` for
literals (including raw/verbatim strings), interpolations and built-in concatenation.
Constant references remain holes even if the entire expression has a compiler constant;
`expandConstants: true` explicitly expands constant string references. Each hole keeps
its source expression, alignment and format. User-defined concatenation stays opaque.
`StartsWith(hole => ...)` tests the first nonempty source segment without evaluating it.

Constructor projection is explicit: `uri.ConstructorArgument("relativeUri")` inspects
the bound source argument before calling `AsBuiltString()`. For a single-string URI
constructor use its `uriString` parameter. No URL-specific policy, overload guessing,
culture formatting or runtime value inference is built into this model. A rule can
therefore distinguish a literal `/details` suffix from `?next=/details`, and inspect
relative URI text without accidentally treating its base URI as the selected value.

## Call and expression views

`call.Expression` and `calls.Expressions()` expose the existing `CodeExpression`
model with the bound invocation's source span, context, original/converted types
and `Facts`. Implicit or invalid calls have no expression view. Conditional
access exposes only the bound call arm, such as `.Load()`, rather than the whole
`receiver?.Load()` expression. `expression.AsInvocation()` returns a bound call
through parentheses and implicit built-in conversions; explicit/user conversions,
conditional-access envelopes, and non-call/invalid expressions return null.
`calls.OutsideExpressionTrees()` is an explicit consumer filter. Ordinary call
queries retain expression-tree occurrences. Built-in projections retain lazy
query caching, occurrence identity and coverage collection dependencies.

## Fluent call chains

`call.Chain()` returns the `CodeCallChain` a call belongs to: the calls that each
receive the previous call's result, in evaluation order. A call links to its instance
receiver or an extension method's `this` argument (in both spellings) through implicit
conversions, and to the receiver tested by an enclosing conditional access, so
`a?.B()?.C()` is one chain starting from `a`. Any other expression ends the chain,
including `await`, explicit casts and arguments. `Root` is the first call's
`Receiver`, null for an ordinary static call; `Local` is the local it reads, if any.
`Before(call)` and `After(call)` split the chain; calls compare equal by source
membership and bound operation, so a call from `Code.Calls` is found in its chain.

`ThroughLocal()` continues a chain whose root is a local across statements: it returns
this chain, the chains whose results are assigned to the local (initializer and simple
assignments) and the chains that start from the local, ordered by source position.
This covers rebinding (`q = q.Where(...)`) and builders that change in place
(`query.AndAlso().WhereGreaterThan(...)`). The search covers the whole executable
body, including nested functions, and is flow-insensitive: statement order, branches
and loops are ignored. It does not follow a second local, a field or a helper's
result, and only `Local`'s type tells a rule whether the local holds a query or, for
example, a session that starts unrelated queries.

## Values in scope

`element.ValuesInScope(type)` and `ValuesInScope<T>()` return the `ScopedValue`s code at
the element's location can read by name whose declared type is the type, derives from
it or implements it: locals whose declaration ends before the location (latest first,
excluding a local inside its own initializer), parameters of the enclosing lambdas,
local functions and member (innermost first), primary constructor parameters, and the
fields and properties of the containing types, ordered by name. A static member, static
lambda or static local function leaves out instance fields, properties and primary
constructor parameters. A static lambda or static local function also leaves out the
locals and parameters of the functions around it, and code in a nested type leaves out
its outer type's instance fields, properties and primary constructor parameters. `Type`
keeps nullable annotations so a policy can reject
`TimeProvider?`; values only reachable through another value are not listed.

## Contextual project scopes

`Code.Calls.InNonTestProjects().InProjectsWithType(contract)` shares evaluated
project classification and contextual type availability with other source queries.
`project.HasType(contract)` requires one match; `project.InspectType(contract)`
retains missing, available and ambiguous outcomes and caches them per context.
Assembly-qualified descriptors can distinguish same-named types. Availability
includes references exposed through extern aliases; it does not imply an
unqualified source name can bind, source usage, or a direct package reference.
Open generic names select definitions; `CodeType.Of<T>()` also resolves ordinary
constructed types and arrays. Nested constructed runtime types remain unavailable
when their outer substitutions cannot be resolved.

## Bound call families

`ToMethodsDeclaredOn(type)` matches the call's normalized declaration owner;
`ToMethodsDeclaredOnOrDerivedFrom(type)` additionally follows the owner's nominal
base classes. These differ from receiver filtering: an inherited member stays
owned by its base type, an override is owned by the overriding type, and an
extension stays owned by its static class in either call spelling. Metadata and
constructed generic owners retain their identity. `ToMethodsMatching("*Async")`
uses the existing case-sensitive glob semantics; `ToMethodsNamed` still means
exact names. Equivalent element predicates are `IsDeclaredOn`,
`IsDeclaredOnOrDerivedFrom`, and `TargetNameMatches`. Compose with `To` to
retain configured signature constraints. Invalid calls never match.

## Configured source-input traversal

```csharp
var adapters = new ExpressionTraversal()
    .ThroughReceiverOf(asEnumerable, asAsyncEnumerable)
    .ThroughArgumentOf(customAdapter, "source");
var result = expression.TraverseInputs(adapters);
var hasQuerySource = result.Values.Any(value => value.TypeIsAssignableTo(queryableType));
```

Configuration is immutable and contains consumer-selected call identities and
input roles. Extension receivers work in both spellings; named arguments retain
their original values and source order. Parentheses and implicit built-in
conversions do not obscure a call. Results include the root and follow configured
inputs in depth-first source order, once per source occurrence and context.

`Status` and typed `Boundaries` distinguish complete traversal, unavailable
binding/inputs, and limits. Defaults are 16 steps and 256 expressions; set
`maxDepth` and `maxExpressions` explicitly when needed. Omitted inputs, implicit
`this`, dynamic calls, conditional-access envelopes, and explicit/user conversions
are unavailable. Unconfigured calls, local/parameter references, and properties
are intentional boundaries by default. Opt into proven local initializers with
`ThroughSingleAssignmentLocals()`:

```csharp
var traversal = adapters.ThroughSingleAssignmentLocals();
var result = expression.TraverseInputs(traversal);
```

The initializer must be the local's only write. Assignments, increments,
deconstruction, ref/in/out escapes, ref aliases and writes in nested functions
prevent proof, regardless of ordinary body-query nesting policy.
`expression.Facts.IsAssignedOnlyByInitializer` exposes that evidence for local
references. Scope analysis is cached within each source membership. Failed proofs
produce `LocalNotSingleAssignment` boundaries; local and call-input chains share
the same traversal limits. Original values and source locations remain available
at the call site and at each initializer. Traversal does not follow method bodies,
property implementations, or runtime aliases. An adapter match proves no purity,
runtime object identity, or permission to remove or rewrite that adapter.

Member references always have source; `Expression` and `Facts` use the same
evidence as `CodeExpression`. `member.References.OutsideNameOf()` and
`type.References.OutsideNameOf()` explicitly exclude compiler-bound nameof
operands; ordinary reference queries retain them. Fix builders continue to withhold observable
rewrites independently of reporting filters.

## Result values of initializers and defaults

`expression.ResultValues()` answers what can supply a value without running anything.
It looks through parentheses, `!`, conditional and switch arms, `??` and built-in casts,
and works the same on `property.Initializer` and `parameter.DefaultValue`:

```csharp
var result = property.Initializer!.ResultValues();
var hasDefault = result.IsNonNullByLanguage;
var masked = result.Values.Where(value => value.IsSuppressed && !value.IsNonNullByLanguage);
```

Each `ResultValue` keeps its evidence separate:

- `Kind`: `Null`, `ReferenceDefault`, `Constant`, `Construction`, `ValueTypeDefault`,
  `ValueTypeValue`, `TypeParameterDefault` or `Unproven`. `null!` stays `Null`,
  `default(Guid)` is `ValueTypeDefault`, and a call with a non-null return annotation
  stays `Unproven`. These facts hold with nullable analysis disabled.
- `Role`: `Direct`, `NonNullLeft` or `Fallback`. The left of `??` supplies the result
  only when it isn't null, so `Maybe() ?? ""` is non-null while `Maybe() ?? null!` isn't.
- `IsSuppressed` and `IsCast`: whether `!` or a built-in cast applies.
- `Anchor` and `Expression`: the written alternative for reporting, and the expression
  beneath its parentheses and suppression. Suppression makes the compiler report
  `FlowState` as not null for both, so a suppressed value's flow state says nothing;
  `DeclaredNullability` still reads the declaration.

Conditions, call arguments and throw arms are not results. Invalid binding, user-defined
conversions, dynamic expressions and exhausted bounds (16 steps and 256 results by
default) become typed `Boundaries`, and `IsNonNullByLanguage` is then false. Locals,
properties and method bodies aren't followed; they are `Unproven`. `NullableOrigins()`
follows locals and reads declarations where nullability evidence matters.

## Multiple argument roles

`calls.WhereAnyArgument(named: ["source", "first", "second"], value: predicate)`
tests original source expressions associated with bound declaration parameters,
including normalized extension receivers. Each matching invocation appears once;
missing roles, omitted defaults, empty params and invalid calls do not match.
`calls.ArgumentsFor("first", "second")` projects every selected value in source
evaluation order, retaining expanded params and defaults. Repeated role names
never duplicate a value. `SourceValues(includeReceivers: true)` includes the
written extension receiver once in both extension spellings; its default remains
false, preserving the existing explicit-argument-only projection. Original type,
contextual conversion, source/context identity and collection metadata survive.

## Type references and object creations

`Code.TypeReferences` selects every written reference to a named or keyword type:
declaration and parameter types, base types, generic arguments, casts, `typeof`,
`nameof`, attribute names, static member qualifiers and the type in `new T()`.
Aliases resolve to their target, including global aliases declared in generated
files, and `var` is not a reference. Keyword spellings count, including `void`,
`nint` and `nuint`. A qualified name
such as `System.DateTime` is one reference; a nested type's outer qualifier is a
separate reference to the outer type. `reference.Type` is the referenced type,
including constructed arguments, and `RefersTo(type)` matches it.
`CodeType.References` selects one type's references with name-based discovery.

```csharp
rules.Rule("ARCH001", "Keep the domain independent of infrastructure.")
    .For(Code.TypeReferences.InNamespace("Shop.Domain.**")
        .Where(reference => reference.Type.IsInNamespace("Shop.Infrastructure.**"))
        .OutsideNameOf())
    .Forbid();
```

`Code.ObjectCreations` selects `new T(...)` and target-typed `new(...)`, with the
bound `Type`, `Constructor`, written `Arguments` and parameter-mapped
`Argument(name)`. `Of<T>()` and `Of(type)` select one created type exactly; open
generic descriptors match every construction. Type-parameter creations remain
selectable but unresolved.

## Fields, properties, parameters and catch clauses

`Code.Fields` yields one candidate per written field variable, sharing the
declaration's modifiers and type syntax; event fields are excluded. Fields expose
`IsConst`, `IsStatic`, `IsReadOnly`, `Type`, `TypeIs` and `Initializer`.
`Code.Properties` exposes accessor shape (`HasGetter`, `HasSetter`, `HasInit`,
`IsAutoProperty`, true only when the compiler supplies a backing field, so abstract,
interface, extern and partial-definition properties are excluded), `Type` and `Initializer`. `Code.Parameters` covers methods,
constructors, operators, delegates, indexers, local functions, primary
constructors and lambdas, with `Ordinal`, `ContainingSymbol`, `IsLambdaParameter`,
`HasDefaultValue` and `DefaultValue`. All three report at their identifier and
share the declaration filters.

`Code.EnumMembers` selects written enum members, which `Code.Fields` leaves out, as
`CodeEnumMember` declarations reported at their name. `Value` is the member's constant
(written or implied by its position), `HasExplicitValue` tells whether it is written,
and `ContainingType` is the enum; attributes and documentation filters work as for
other declarations.

`Code.Catches` selects written catch clauses. `ExceptionType` is null for
`catch { }`; `Catches(type)` matches the declared type exactly and
`CatchesAnyException` also covers `System.Exception` and `System.Object`.
`HasFilter`, `Filter`, `Body`, `IsEmpty` and `Rethrows` (a `throw;` outside nested
handlers and functions) describe the handler. Findings report at the clause
header, from `catch` through its declaration and filter.

## Enclosing code

Every reportable element can ask where it runs. `element.IsInType(type)` tests the type
whose code contains it and the types containing that one, by `CodeType` identity.
`ContainingMethod()` is the method, constructor, accessor or operator whose body contains
it, walking out of lambdas and local functions; it is null in field initializers. Code in
a lambda or local function belongs to the type and method that declare it.

Loops and exception handlers are read within the element's own function, because a
lambda or local function runs at another time. `EnclosingLoop()` returns the nearest for,
foreach, while or do statement as a `CodeNode<StatementSyntax>`, and `IsInLoop()` tests
for one. `IsGuardedByCatchAll()` tells whether a try statement guards the element with a
catch clause that catches any exception. `UnguardedHandler()` returns the `HandlerClause`
(`None`, `Catch` or `Finally`) the element runs in, unless such a try statement inside the
clause guards it; a failure there replaces the exception being handled. **Catch filters
are not evaluated**: a clause catching `Exception` guards the code even when its filter
could decline an exception. `new CodeCatch(source, clause)` gives the same view of any
written catch clause, such as one of a try statement's `Catches`.

`CodeFile.RelativePath` is the path below the project directory (null for a linked file
outside it) and `HasTopLevelStatements` marks the program's entry point. `CodeFile.Lines`
counts physical lines, without the empty one after a final line break, and `CodeLines`
counts those holding a token or preprocessor directive, so blank lines, comments and
disabled text are left out, as in `.Require(file => file.Lines <= 400)`. On type
definitions, `IsTopLevelProgram` recognizes the `Program` class generated for top-level
statements, including a partial declaration of it, and `HasOnlyStaticMembers` tells
whether every declared member is static, a constant or a nested type. `CodeBody.BlankLines`
counts whitespace-only lines inside a block, such as between a test's Arrange, Act and
Assert sections, and follows the body's nested-function policy.

`CodeBody.CyclomaticComplexity` is McCabe's cyclomatic complexity of the code as written:
its two-way decisions plus one. Each `if`, `while`, `do`, `foreach`, `for` with a condition,
`?:`, `&&`, `||`, `??`, `??=`, `?.`, `catch`, catch filter, `when` clause, pattern `and`
and `or`, case label and switch-expression arm is a decision; `default` labels and `_` or
`var` arms match anything and are not. Lambdas, anonymous methods and local functions are
separate functions, so it never counts them, even when one is the whole scope;
`NestedBodies()` measures each one. Branches the compiler adds, such as `foreach`
disposal, are not counted.

`CodeBody.CognitiveComplexity` follows SonarSource's Cognitive Complexity specification.
Each `if`, `?:`, `switch`, loop and `catch` costs one plus its nesting level and nests its
contents. `else`, `else if`, `goto`, labeled `break` and `continue`, and direct recursion
cost one. In a logical expression, each change of operator in source order costs one, so
`a && b && (c && d)` costs one and `a || b && c || d` three; the same holds for pattern
`and` and `or`, and a negation or other expression starts a new one. Case labels, `??`
and `?.` cost nothing. Lambdas, anonymous methods and local functions add a nesting level
and count toward the function declaring them, including their calls back to it. Like
SonarSource's C# analyzer, it recognizes only direct recursion, once per function.

```csharp
rules
    .Rule("STYLE010", "Split methods whose cognitive complexity exceeds 15.",
        fixComplexity: RuleFixComplexity.Complex)
    .For(Code.Methods.Where(method => method.Body()?.CognitiveComplexity > 15))
    .WithEvidence(method => $"cognitive complexity {method.Body()!.CognitiveComplexity}")
    .Forbid();
```

Both metrics read syntax alone, except that recursion binds calls with the function's name
and an argument count it accepts; an unqualified call resolves from declarations instead
when no other member, parameter or local of that name could capture it.

## Tasks, signatures and overloads

`type.IsTask()` recognizes the framework's `Task`, `Task<T>`, `ValueTask` and
`ValueTask<T>` by identity, never other awaitable types; `UnwrapTask()` returns the result
of `Task<T>` or `ValueTask<T>`, or the type itself. `await.AwaitedCall()` on a
`CodeExpression` is the call an await expression awaits, through conversions and a
`ConfigureAwait` call, as in `await SaveAsync().ConfigureAwait(false)`.

`method.ImplementsOrOverrides()` tells whether another declaration decides a method's
signature and parameter names: it overrides a base member or implements an interface
member, explicitly or implicitly. `IsEventHandler()` recognizes an `object` sender followed
by `EventArgs` or a derived type.

`method.AddingParameter(type, matchNames: true)` enumerates same-name, same-static-shape
overloads that add one parameter of the type while keeping the others in order, with
their names, ref kinds and generic arity. With `matchNames: false` only the retained types
must match. Types compare by symbol identity, ignoring nullable annotations, and generic
overloads compare with the call's type arguments (with `matchNames: false`, with the
original method's type parameters). The consumer chooses visibility and ambiguity policy;
this is candidate discovery, not proof that the overload behaves the same.

`CodeType.FromSymbol(namedType)` captures a compiler-bound named type as a descriptor,
including its nested metadata name, assembly name and constructed arguments from both the
type and its containing types. Original definitions produce open descriptors, so
`CodeType.FromSymbol(type.OriginalDefinition)` is a set key for a generic type and all its
constructions. `operation.WithoutConversions(includeExplicit: false)` returns the operand
inside conversion operations; casts remain unless requested.

## Culture and clock calls

These classify common framework APIs. They do not choose which culture or clock an
application should use.

- `call.ComparesWithCulture()` recognizes string and character comparisons, casing and
  string sorting that pass no comparison, comparer or format provider.
- `call.FormatsWithCulture()` recognizes number and date formatting and parsing, and
  composite formatting, without a format provider. `hole.FormatsWithCulture()` on a
  `CodeNode<InterpolationSyntax>` reads one interpolation hole: a fraction, a date or time
  without an invariant format, or an integer with a format that groups digits. Integer
  signs alone and invariant date formats (`O`, `R`, `s`, `u`, `c`) do not count; integer
  parsing counts when its number styles aren't constant or allow group separators, a
  decimal point or a currency symbol.
- `call.WaitsWithoutTimeProvider()` recognizes `Task.Delay`, a timed `WaitAsync`,
  `Thread.Sleep` and `CancelAfter` without a TimeProvider. `CancelAfter` on a local source
  created with a TimeProvider uses that one.
- `creation.TimesWithoutTimeProvider()` recognizes a `PeriodicTimer`, a threading or timers
  `Timer`, or a `CancellationTokenSource` with a delay, without a TimeProvider.

## Minimal API routes

`Code.Routes` selects routes mapped with `MapGet`, `MapPost`, `MapPut`, `MapDelete`,
`MapPatch`, `MapMethods`, `MapFallback` or `Map`, and `Code.RouteGroups` selects groups
mapped with `MapGroup`. Apply project filters explicitly. A `CodeRoute` exposes:

- `Mapping`, the mapping call, where findings report;
- `Path`, the pattern after the constant prefixes of its groups, such as
  `/api/orders/{id}`, or null when a prefix or the pattern isn't a constant;
- `Configuration`, the calls chained onto the mapping, and `GroupConfiguration`, those
  chained onto its groups;
- `HandlerExpression`, the written lambda or method group, and `Handler`, its method,
  including a lambda's own symbol; both are null for a group;
- `IsConfiguredWith(member, includeGroups: false)`, whether a configuration call binds to
  the member.

Group builders are followed through local initializers, not assignments, up to ten local
hops per group. A local or call holding the application rather than a group, such as
`var app = builder.Build();` in top-level statements or `WebApplication.Create()`, is the
application itself, so its routes have no prefix. Unknown patterns remain null; route
metadata is not an authorization analysis and no framework code executes.

## String templates and collection initialization

`AsBuiltString(expandConstants: true, stringOperandsOnly: true)` rejects top-level
concatenations whose operands are not both strings, without restricting interpolation
holes; `AsBuiltString(expandConstants: false)` remains available. Both arguments are
required when specifying `stringOperandsOnly`. `built.CoalesceLiterals()` merges
adjacent literal parts and keeps the first part's location. `part.FormattingSyntax`
preserves written alignment and format clauses, including punctuation, for exact
string-template contracts.

`expressions.WithCollectionExpressionTarget()` selects parameterless List, HashSet and
Dictionary creation, rank-one arrays and `Array.Empty` calls in target-typed positions.
Interface targets remain candidates, but their automatic fixes are withheld when the
concrete type would change.

Syntax roots and file-scoped `Nodes<T>()` apply place filters before enumerating
documents. Each source caches its syntax inventory, including structured trivia; narrower
queries cannot truncate later unrestricted or base-syntax-type queries.
