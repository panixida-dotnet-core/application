# PANiXiDA.Core.Application

`PANiXiDA.Core.Application` is a .NET library with application-layer abstractions for Clean Architecture, CQRS, and DDD-based services.

It defines contracts and small reusable building blocks for commands, queries, handler authorization, request behaviors, domain event publishing, command and event scheduling, unit-of-work orchestration, read repositories, aggregate tracking, file storage, and read-side paging helpers. The package intentionally does not provide a concrete mediator, database provider, dependency injection module, or transport-specific implementation.

## Status

[![CI](https://github.com/panixida-dotnet-core/application/actions/workflows/ci.yml/badge.svg)](https://github.com/panixida-dotnet-core/application/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/PANiXiDA.Core.Application.svg)](https://www.nuget.org/packages/PANiXiDA.Core.Application)
[![NuGet downloads](https://img.shields.io/nuget/dt/PANiXiDA.Core.Application.svg)](https://www.nuget.org/packages/PANiXiDA.Core.Application)
[![Target Framework](https://img.shields.io/badge/target-net10.0-512BD4)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

## Features

- CQRS request contracts: `ICommand<TResult>`, `IQuery<TResult>`, and `IRequest<TResult>`.
- Mediator contracts for command/query dispatch and handler implementation.
- Pipeline behavior contracts for before, after, finally, and exception request stages, including failure-result proposals after successful cleanup.
- Built-in behaviors for permission-based authorization, FluentValidation request validation, transaction start, commit, cleanup, and domain event publishing.
- Transport-independent current caller information and handler-level authentication and permission requirements.
- FluentValidation extensions for converting single-property and complex domain factory `Result<T>` errors into validation failures.
- Event bus and event handler abstractions for `DomainEvent` integration.
- A shared scheduler contract with typed command and domain event overloads for delayed delivery or delivery at a specified time.
- Unit of work, read repository, and aggregate tracker abstractions for application persistence boundaries.
- Provider-independent optimistic concurrency exceptions and a behavior that maps them to conflict results.
- Logging abstractions for application handlers through `Microsoft.Extensions.Logging.Abstractions`.
- File storage abstraction for uploading, downloading, and deleting content by caller-supplied keys, including signed URLs for direct transfers.
- `IReadModel` marker interface for immutable read-side result models.
- Read-side helper models for page-based pagination, cursor pagination, multi-field sorting, filtering, and validated result limits.
- Immutable sorting criteria, optional default merging, and generated read-model-specific FluentValidation validators.

## Requirements

- .NET 10 SDK
- Nullable reference types enabled in consuming projects is recommended

## Installation

```xml
<ItemGroup>
  <PackageReference Include="PANiXiDA.Core.Application" Version="7.0.*" />
</ItemGroup>
```

## Application conventions

The package enables diagnostics automatically. Most architecture checks run in assemblies
whose names end in `.Application`. Querying and read repository contract checks also run in
other production projects that receive the package's analyzer assets. To treat the default
warnings as errors, add this to `.editorconfig`.

```ini
[*.cs]
dotnet_analyzer_diagnostic.category-PApplication.severity = error
```

Application slice and `Abstractions` checks include generated declarations. File placement checks
and the related code fixes apply to authored declarations.

Apply available fixes in the IDE or run `dotnet format analyzers` from the solution root.
A type rename fix requires the source file to already have the target name. Use
`dotnet format analyzers --verify-no-changes` to check for formatter changes and
`dotnet build` to enforce diagnostics configured as errors.

## Basic Usage

`Microsoft.Extensions.Logging.Abstractions` is a transitive dependency, so application
handlers can use `ILogger<T>` without a separate package reference. Configure logging
providers in the host application.

### Command Contract

```csharp
using Microsoft.Extensions.Logging;

using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
using PANiXiDA.Core.ResultPattern;

public sealed record PingCommand : ICommand<Result>;

public sealed class PingCommandHandler(ILogger<PingCommandHandler> logger) : ICommandHandler<PingCommand, Result>
{
    public Task<Result> HandleAsync(
        PingCommand command,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling ping command");
        return Task.FromResult(Result.Success());
    }
}
```

### Scheduling

`IScheduler` schedules commands and domain events using a delay (`ScheduleAsync`)
or an absolute time (`ScheduleAtAsync`). Overloads are selected by message type.

```csharp
using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
using PANiXiDA.Core.Application.Messaging.Scheduling;
using PANiXiDA.Core.Domain.DomainEvents;
using PANiXiDA.Core.ResultPattern;

public sealed class OrderScheduling(IScheduler scheduler)
{
    public async Task ScheduleAsync(
        ICommand<Result> command,
        DomainEvent occurredEvent,
        DateTimeOffset publishAt,
        CancellationToken cancellationToken)
    {
        await scheduler.ScheduleAsync(command, TimeSpan.FromMinutes(15), cancellationToken);
        await scheduler.ScheduleAtAsync(occurredEvent, publishAt, cancellationToken);
    }
}
```

Scheduling does not wait for handlers or return command results. Events must describe
facts that have already occurred; only their publication is delayed. Infrastructure
adapters provide the implementation and define persistence and delivery guarantees.

### Query Contract

```csharp
using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
using PANiXiDA.Core.Application.Querying;
using PANiXiDA.Core.ResultPattern;

public sealed record NameReadModel(Guid Id, string Name) : IReadModel;

public sealed record GetNameQuery(Guid Id) : IQuery<Result<NameReadModel>>;

public sealed class GetNameQueryHandler
    : IQueryHandler<GetNameQuery, Result<NameReadModel>>
{
    public Task<Result<NameReadModel>> HandleAsync(
        GetNameQuery query,
        CancellationToken cancellationToken)
    {
        var readModel = new NameReadModel(query.Id, "PANiXiDA");

        return Task.FromResult(Result.Success(readModel));
    }
}
```

Query result payloads should implement `IReadModel`. Collections, pagination
models, and result wrappers may contain read models, but domain entities,
aggregate roots, value objects, enumerations, and strongly typed identifiers
must not cross the read-side boundary.

Concrete read models and custom filters should be declared as records.
Because marker interfaces cannot enforce the declaration kind, consuming
applications should protect this convention with architecture tests.

### Page-Based Query Result

```csharp
using PANiXiDA.Core.Application.Querying.Pagination;

var result = PaginationResult<string>.Create(
    items: ["first", "second"],
    pageNumber: 1,
    pageSize: 10,
    totalCount: 2);

var hasNextPage = result.HasNextPage;
```

### Cursor-Based Query Result

```csharp
using PANiXiDA.Core.Application.Querying.Cursor;

var result = CursorPaginationResult<string>.Create(
    items: ["first", "second"],
    limit: 10,
    nextCursor: "cursor-2",
    hasNextPage: true);
```

### Limited Queries

`LimitParameters` carries the requested result count without pagination and defaults to 20. Its validator
accepts values from 1 through 200. Constructing the parameters preserves the supplied
value; validation reports invalid input without clamping it.

```csharp
using FluentValidation;
using PANiXiDA.Core.Application.Querying.Limiting;

public sealed record GetOptionsQuery(LimitParameters Limit);

public sealed class GetOptionsQueryValidator : AbstractValidator<GetOptionsQuery>
{
    public GetOptionsQueryValidator()
    {
        RuleFor(query => query.Limit)
            .NotNull()
            .SetValidator(new LimitParametersValidator());
    }
}
```

For example, `new GetOptionsQuery(new LimitParameters())` uses the default limit of 20
and passes validation. An explicit limit overrides the default.
Use `NotNull()` alongside `SetValidator()` to reject missing parameters.

### Pagination Validation

`PaginationParametersValidator` requires a positive `PageNumber`, a `PageSize` from
1 through 200, and an offset that fits in `Int32`. Compose it into the query validator:

```csharp
using FluentValidation;
using PANiXiDA.Core.Application.Querying.Pagination;

public sealed record GetPageQuery(PaginationParameters Pagination);

public sealed class GetPageQueryValidator : AbstractValidator<GetPageQuery>
{
    public GetPageQueryValidator()
    {
        RuleFor(query => query.Pagination)
            .NotNull()
            .SetValidator(new PaginationParametersValidator());
    }
}
```

Validation leaves the supplied parameters unchanged. Existing `Skip` and `Take`
calculations keep their behavior; validate the parameters before using them in a query.

### Sorting

`SortingParameters(SortField[] Fields)` preserves criterion order. Directions are
`SortDirection.Asc` and `Desc`; empty sorting adds no implicit `Id`.

```csharp
using PANiXiDA.Core.Application.Querying.Sorting;

var sorting = SortingParameters.Of(
    new SortField("department.name", SortDirection.Desc),
    new SortField("name"));

var effectiveSorting = sorting.WithDefault(SortingParameters.Descending("createdAt"));

SortField.TryParse("department.name:desc", out var field);
```

`WithDefault` appends missing fields, preserving explicit directions and precedence.
Paths are compared without regard to case. Use `None` for empty sorting; `Ascending`
and `Descending` create a single criterion. The supplied array is retained; validate
parameters before use or merging.

`TryParse` accepts `field`, `field:asc`, and `field:desc` without regard to case.
It parses individual values such as those in `?sort=name:asc&sort=department.name:desc`.
HTTP binding and OpenAPI documentation belong to the transport adapter.

### Sorting Validation

The included generator creates `<ReadModelName>SortingValidator` for concrete
source-declared `IReadModel` types, without attributes or runtime property reflection.

```csharp
using FluentValidation;
using PANiXiDA.Core.Application.Querying;
using PANiXiDA.Core.Application.Querying.Sorting;

public sealed record DepartmentReadModel(string Name);
public sealed record UserReadModel(string Name, DepartmentReadModel? Department) : IReadModel;
public sealed record GetUsersQuery(SortingParameters Sorting);

public sealed class GetUsersQueryValidator : AbstractValidator<GetUsersQuery>
{
    public GetUsersQueryValidator()
    {
        RuleFor(query => query.Sorting)
            .NotNull()
            .SetValidator(new UserReadModelSortingValidator());
    }
}
```

The abstract `SortingParametersValidator` holds all rules: non-null criteria, valid
paths and directions, supported fields, and no duplicates. Empty sorting is valid;
there is no criterion count limit. Errors retain paths such as `Sorting.Fields[0].Field`.

- Paths use public scalar CLR properties, including inherited and nested properties.
  `name` and `nameof(UserReadModel.Name)` are equivalent; JSON renames are ignored.
- Collections, indexers, and unreadable properties are excluded. At the first repeated type, scalar fields such as `manager.name` remain available; further nesting stops.
  Generic roots and ambiguous names produce compiler errors.
- Register the query validator in the application's validation pipeline.
  Applying sorting to `IQueryable` belongs to the persistence adapter.

## Request Behaviors

The package includes reusable mediator behavior implementations for authorization, request validation, command transaction orchestration, domain event publication, and optimistic concurrency handling.

The before, after, and finally contracts live in `PANiXiDA.Core.Application.Messaging.Behaviors.Abstractions`
and require `TMessage : IMessage`. Concrete behaviors define their request, command, and handler constraints.

- `AuthorizationBehavior<TMessage, TResult, THandler>` checks authentication and permissions declared by handlers implementing `IRequireAuthorization`.
- `ValidationBehavior<TMessage, TResult, THandler>` validates requests with registered FluentValidation `IValidator<TMessage>` implementations and returns a failed `Result` before the handler runs when validation fails.
- `BeginTransactionBehavior<TMessage, TResult, THandler>` starts a transaction before a command handler runs.
- `PublishDomainEventsBehavior<TMessage, TResult>` accepts the shared `IMessage` contract, skips queries before accessing aggregate tracking, and otherwise publishes and clears events using the supplied result.
- `SaveChangesBehavior<TMessage, TResult>` saves pending changes after a successful command result, with or without an active transaction.
- `CommitTransactionBehavior<TMessage, TResult, THandler>` commits the active transaction after a successful command result.
- `CleanupTransactionBehavior<TMessage, TResult, THandler>` rolls back failed command transactions, disposes transaction resources, and returns the supplied result unchanged.
- `ConcurrencyExceptionBehavior<TMessage, TResult>` is a finally behavior that replaces a null or successful result with a conflict failure for a direct `ConcurrencyException`. Otherwise, it returns the supplied result unchanged.

Transaction cleanup always attempts disposal, even if rollback fails. A single failure retains its original exception instance and stack trace. When cleanup adds failures to the command exception, or both rollback and disposal fail, the behavior throws an `AggregateException` containing the failures in execution order, with the command exception first. Existing aggregates are preserved; use `Flatten()` to inspect nested failures. If cleanup succeeds, the mediator remains responsible for propagating the original command exception unless a configured finally behavior handles it by returning a new failure result. A single cancellation remains cancellation; cancellation combined with another failure is reported as an aggregate failure.

Transaction behaviors require `ICommand<TResult>`. `IRequest<TResult>` and `IDomainEvent` share the `IMessage` marker from `PANiXiDA.Core.Domain.Abstractions`. `PublishDomainEventsBehavior<TMessage, TResult>` and all three message behavior contracts accept that marker, so the same behavior can be used with requests and events. It returns immediately for any `IQuery<Result>` without publishing or clearing tracked events. An event pipeline must still invoke the behavior after successful handler completion; declaring the shared contract does not configure a messaging adapter.

A consuming mediator implementation should register these behaviors in a deterministic order. A typical command pipeline is:

```text
before:  AuthorizationBehavior
before:  ValidationBehavior
before:  BeginTransactionBehavior
handler: ICommandHandler<TCommand, TResult>
after:   PublishDomainEventsBehavior
after:   SaveChangesBehavior
after:   CommitTransactionBehavior
finally: CleanupTransactionBehavior
finally: ConcurrencyExceptionBehavior
```

For external delivery, this order requires an outbox-backed `IEventBus`: queue events before saving, persist them atomically with business changes, and deliver them only after commit.

The exact registration mechanism depends on the mediator or composition root used by the consuming application.
A consuming mediator should continue to the handler when a before behavior returns `Result.Success()`.
When a before behavior returns a failed `Result`, the mediator should stop the pipeline and return a failed request `TResult` with the same errors.

### Handler Transactions

Implement `IRequireTransaction` from `PANiXiDA.Core.Application.Persistence` on command
handlers that need automatic transactions. The mediator must bind the actual handler
as `THandler` for all three transaction behaviors and skip them for unmarked handlers.
Saving changes, domain event publication, and authorization are independent of this marker.

### Optimistic Concurrency

Persistence adapters report optimistic concurrency conflicts with `ConcurrencyException` from `PANiXiDA.Core.Application.Persistence.Errors`. `ConcurrencyExceptionBehavior<TMessage, TResult>` converts direct conflicts to `Error.Conflict`, preserving existing failed results and leaving other exceptions unhandled.

`FinallyAsync` returns `Task<Result?>`: behaviors pass the current result through or replace it. Mediator adapters must pass the returned result to the next behavior and accept exception handling only after all cleanup succeeds. Cleanup failures retain the original processing exception.

Existing finally implementations must adopt the new return type. Provider exception translation and Wolverine integration require separate adapter changes.

### Handler Authorization

Implement `IRequireAuthorization` on a command or query handler and provide
`ICurrentUser` from a validated, authenticated identity. Both interfaces are in
`PANiXiDA.Core.Application.Authentication.Abstractions`.

- `AllPermissions`: the caller must have every declared permission.
- `AnyPermissions`: when non-empty, the caller must have at least one declared permission.
- Both conditions apply together. Empty collections require authentication only.

```csharp
using PANiXiDA.Core.Application.Authentication.Abstractions;
using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
using PANiXiDA.Core.ResultPattern;

public sealed record AuthorizedPingCommand : ICommand<Result>;

public sealed class AuthorizedPingHandler
    : ICommandHandler<AuthorizedPingCommand, Result>, IRequireAuthorization
{
    public static IReadOnlyCollection<string> AllPermissions => ["messages.ping"];

    public Task<Result> HandleAsync(
        AuthorizedPingCommand request,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Result.Success());
    }
}
```

Register `AuthorizationBehavior<,,>` before validation and transactions for handlers
implementing `IRequireAuthorization`, binding their actual type as `THandler`.
The consuming mediator is responsible for registration and execution.

The behavior returns `Unauthorized` for unauthenticated callers, `Forbidden` for
missing permissions, and `Unexpected` for null permission collections or null,
empty, or whitespace permission names.
Permission names in failure messages are sorted using `StringComparer.Ordinal`.

`Authentication.ClaimTypes.Permission` is `"permission"`. Roles do not implicitly grant
permissions. Token validation and `ICurrentUser` belong to transport adapters;
resource-specific access rules belong to the application.

## Generated enums

For each public, concrete `Enumeration<T>` in `Shop.Domain`, the generator exposes a
matching enum in `Shop.Application.Enumerations`. Use it in Presentation DTOs without
referencing Domain.

```csharp
using Shop.Application.Enumerations;

public sealed record OrderResponse(OrderStatus Status);
```

Declare public static readonly fields with unique constant `int id` arguments, such as
`Draft = new(42, nameof(Draft))`. Build Domain with `PANiXiDA.Core.Domain` 5.0.14 or
later. The generated `OrderStatus.Draft` has value `42`. Missing or ambiguous IDs
produce `PAPPLICATION106`. Labels and ranks are copied to `[Display(Name = ..., Order = ...)]`.

In Application, validate with `RuleFor(x => x.Status).IsInEnum()`. Use
`command.Status.ToDomain()` to get the declared domain instance and
`order.Status.ToEnum()` to map it back. For optional values use `?.ToDomain()`
or `?.ToEnum()`. Both methods throw `InvalidOperationException` for undeclared IDs.

Use `command.Status.ToDomainResult()` to get a `Result<TDomain>`. An unknown ID
returns a validation error with the enum type name as the field, such as `OrderStatus`.

JSON uses member names and the standard `JsonStringEnumConverter<TEnum>` with
integer values disabled. It accepts case-insensitive names and comma-separated
combinations. Display labels do not change the JSON contract.

## Domain Value Validation

`MustBeValidDomainValue` adds a FluentValidation rule that calls a domain value factory returning `Result<T>`.
When the factory fails, each result error message is added as a validation failure for the current property.
Nested validators and collection rules preserve the full property path, such as `Filter.Type` or `Items[0].Type`,
including names set with `OverridePropertyName`.

```csharp
using FluentValidation;
using PANiXiDA.Core.Application.Validation;
using PANiXiDA.Core.ResultPattern;

public sealed record CreateUserCommand(string Email);

public sealed class CreateUserCommandValidator : AbstractValidator<CreateUserCommand>
{
    public CreateUserCommandValidator()
    {
        RuleFor(command => command.Email)
            .MustBeValidDomainValue(Email.Create);
    }
}

public sealed record Email(string Value)
{
    public static Result<Email> Create(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Result.Failure<Email>(Error.Validation("Email is required."));
        }

        return Result.Success(new Email(value));
    }
}
```

`MustBeValidDomainResult` validates several request values with one domain factory and uses each error's
`Error.FieldMetadataKey` value as the FluentValidation property path. Errors without field metadata fall back
to the current rule path.

```csharp
using FluentValidation;
using PANiXiDA.Core.Application.Validation;
using PANiXiDA.Core.ResultPattern;

public sealed record CreateDamageRangeCommand(
    int MinimumDamage,
    int MaximumDamage);

public sealed class CreateDamageRangeCommandValidator
    : AbstractValidator<CreateDamageRangeCommand>
{
    public CreateDamageRangeCommandValidator()
    {
        RuleFor(command => command)
            .MustBeValidDomainResult(command => DamageRange.Create(
                command.MinimumDamage,
                command.MaximumDamage));
    }
}

public sealed record DamageRange(
    int MinimumDamage,
    int MaximumDamage)
{
    public static Result<DamageRange> Create(
        int minimumDamage,
        int maximumDamage)
    {
        if (maximumDamage < minimumDamage)
        {
            return Result.Failure<DamageRange>(
                Error.Validation(
                        "Maximum damage cannot be less than minimum damage.")
                    .WithField(nameof(MaximumDamage)));
        }

        return Result.Success(
            new DamageRange(minimumDamage, maximumDamage));
    }
}
```

## File Storage

`IFileStorage` in `PANiXiDA.Core.Application.Storage` provides provider-independent
file operations using string keys and cancellation tokens:

- `UploadAsync` uploads a stream with a content type, reads from its current position,
  and leaves it open. Uploads to an existing key replace its content.
- The metadata overload of `UploadAsync` also accepts caller-defined metadata and returns
  `FileUploadResult` with the version created by that upload.
- `DownloadAsync` returns a stream the caller must dispose; missing files raise `FileNotFoundException`.
  Its version overload downloads exactly the requested version and fails if that version is absent.
- `GetMetadataAsync` reads the stored content type, size, optional version identifier, and
  caller-defined metadata without downloading content. Its version overload reads exactly
  the requested version without falling back to the current one.
  It returns `FileMetadata` or `null` if the file does not exist. Access failures, an unavailable
  storage location, and other provider errors propagate; cancellation is honored.
- `GetVersionsAsync` lazily enumerates content versions of an exact key, handling provider
  pagination inside the adapter. It excludes deletion markers, includes historical content
  when the current file is deleted, and does not guarantee ordering.
- `DeleteAsync` deletes a file and succeeds if it is already absent.
- `GetPresignedUploadUrlAsync` accepts a key, content type, and size and returns a signed `PUT` URL.
- `GetPresignedDownloadUrlAsync` accepts a key, file name, and content type and returns a signed `GET` URL.
  Its version overload binds the URL to one version even if newer content is uploaded.

Results in `Storage.Models` include `FileMetadata` (`ContentType`, `Size`, required `Metadata`, optional `VersionId`),
`PresignedUploadUrl` (`Url`, `ExpiresAt`, `RequiredHeaders`), and `PresignedDownloadUrl`
(`Url`, `ExpiresAt`). Metadata size is a `long` measured in bytes, including zero for
empty files. `VersionId` is an opaque, provider-specific storage version identifier; it is
`null` when the provider does not report one. Stored metadata still requires application-level
validation. Metadata names omit provider header prefixes. Adapters supply the `Metadata` dictionary,
using `ReadOnlyDictionary<string, string>.Empty` when no caller metadata exists. The model retains
the supplied dictionary. `FileVersion` contains an opaque `VersionId` and `LastModified`.
Inspect a specific version to read its caller-defined metadata; version listings do not contain it.
Use signed URLs unchanged and send required upload headers with the declared
content type and size.

Use `FileMetadataNames.OperationAttemptId` from
`PANiXiDA.Core.Application.Storage.Constants` for the shared
`operation-attempt-id` metadata name when correlating a storage operation,
such as a content update or relocation, with its stored version.

To correlate a direct upload with an application operation, use the metadata overload:

```csharp
var upload = await storage.GetPresignedUploadUrlAsync(
    key: "personal/user-id/file-id",
    contentType: "image/png",
    size: 1024,
    metadata: new Dictionary<string, string>
    {
        [FileMetadataNames.OperationAttemptId] = operationAttemptId.ToString()
    },
    cancellationToken: cancellationToken);
```

Metadata names omit provider prefixes. Adapters bind the metadata to the signed request and
include any required provider headers in `RequiredHeaders`. Clients must send those headers
unchanged. The existing overload remains available for uploads without caller metadata.
Storage adapters must implement both overloads; silently dropping metadata is not supported.
A signed URL can be reused until it expires. Verify the stored version and operation marker
before accepting new content; URL generation alone does not confirm a completed upload.

Applications own keys, metadata, authorization, and upload verification. Infrastructure
adapters configure the provider, storage location, optional prefix, and URL lifetime.
This package defines contracts only; generating a URL does not verify or transfer content.

`CopyAsync(sourceKey, sourceVersionId, destinationKey, contentType, size, metadata, cancellationToken)`
copies an exact source version and returns `FileCopyResult.VersionId` for the destination.
It leaves the source intact and replaces caller metadata with the supplied metadata.
Supply the actual source version size in bytes; adapters can use it to choose multipart copying
and calculate part ranges without an extra metadata request. Size does not resize or truncate the copy.
Provider copy size limits and errors propagate. A timeout or cancellation can occur after a copy succeeds;
use operation metadata to recover the created version.

`DeleteAsync(key, versionId, cancellationToken)` permanently removes only that version,
without creating a delete marker or deleting other versions. Removing a current version can reveal
an older version; callers must coordinate deletion with their active-version records.

## Repository Abstraction Ownership

Repository contracts are split by architectural responsibility:

| Contract | Package | Namespace | Responsibility |
| --- | --- | --- | --- |
| `IReadRepository<TId>` | `PANiXiDA.Core.Application` | `PANiXiDA.Core.Application.Persistence` | Read-side existence checks used by application queries and validation. |
| `IRepository<TId, TAggregateRoot>` | [`PANiXiDA.Core.Domain`](https://github.com/panixida-dotnet-core/domain#repository-abstraction-ownership) | `PANiXiDA.Core.Domain.Abstractions` | Loading and persisting aggregate roots through the domain boundary. |

`IReadRepository<TId>` provides `ExistsByIdAsync` and `AnyAsync`.
Its identifier should be a primitive read-side value such as `Guid`.
Additional read repository methods may accept primitive values or application
parameter models composed exclusively from primitive values, and should return
`IReadModel` payloads, optionally wrapped in collections or pagination models.
Read repository contracts must not use types from the Domain layer.
The aggregate repository contract is intentionally not defined by this package; reference `PANiXiDA.Core.Domain` when a repository works with aggregate roots.

For a child collection with its own read queries, declare the contract in the
aggregate's `Abstractions` folder. For `Product.Variants`, use
`IProductVariantsReadRepository : IReadRepository<Guid>` in
`Products/Abstractions` and keep the domain entity in
`Products/Entities/ProductVariants`. Use the parent ID to scope child queries.

## API Overview

### Messaging

- `IMediator` dispatches commands and queries.
- `IScheduler` schedules command dispatch and domain event publication through typed `ScheduleAsync` and `ScheduleAtAsync` overloads.
- `IRequestHandler<TRequest, TResult>` is the common command and query handler contract.
- `ICommandHandler<TCommand, TResult>` handles state-changing requests.
- `IQueryHandler<TQuery, TResult>` handles read-only requests.
- `IReadModel` identifies query and read repository result payloads.
- `IBeforeMessageBehavior<TMessage>` runs before a handler and returns `Result.Success()` to continue request processing, or a failed `Result` to stop it.
- `IAfterMessageBehavior<TMessage, TResult>` runs after a handler returns a result and is defined in the shared message behavior abstractions namespace.
- `IFinallyMessageBehavior<TMessage, TResult>` runs after message processing completes or fails and returns the current result or a replacement for the next finally behavior.
- `ConcurrencyExceptionBehavior<TMessage, TResult>` maps direct optimistic concurrency exceptions to `Error.Conflict` without replacing existing failure results.

### Validation

- `MustBeValidDomainValue` validates a property through a domain factory that returns `Result<T>` and maps failed result errors to FluentValidation failures.
- `MustBeValidDomainResult` validates a property or request through a domain factory and maps error field metadata to FluentValidation property paths.

### Domain Events

- `IEventBus` publishes domain events.
- `IEventHandler<TEvent>` handles a specific domain event type.
- `IAggregateTracker` tracks aggregate roots touched during a request so their domain events can be published and cleared.

### Persistence

- `IRequireTransaction` declares automatic transaction requirements on command handlers.
- `IUnitOfWork` defines persistence and transaction operations. `SaveChangesAsync` saves pending changes without committing the transaction.
- `IReadRepository<TId>` defines read-only `ExistsByIdAsync` and `AnyAsync` checks.
- `ConcurrencyException` reports an optimistic concurrency conflict independently of a database provider.
- Aggregate persistence uses `IRepository<TId, TAggregateRoot>` from `PANiXiDA.Core.Domain`.

### Querying Models

- `IReadModel` identifies immutable read-side result models.
- `PaginationParameters` calculates `Skip` and `Take` for page-based reads.
- `PaginationResult<TItem>` returns page metadata and items.
- `CursorPaginationParameters` represents cursor pagination input.
- `CursorPaginationResult<TItem>` returns cursor pagination metadata and items.
- `SortingParameters` is a positional record with a `SortField[]`, a `SortDirection` per field, and optional default merging.
- `SortingParametersValidator` is the abstract base for validating criterion structure, supported fields, and duplicates.
- Generated `<ReadModelName>SortingValidator` classes validate supported CLR paths discovered from `IReadModel` at compile time.
- `IFilter` identifies application query filter records.

## Configuration

The package does not require runtime configuration. Consumers provide concrete implementations for mediator dispatch, persistence, event bus delivery, command and event scheduling, aggregate tracking, file storage, and dependency injection registration.

## Development

### Native AOT

Native AOT and trimming analyzers are enabled for the runtime library. Sorting
field discovery runs at compile time; the source generator is not a runtime dependency.
FluentValidation still uses expression trees and member metadata at runtime.
Full Native AOT compatibility must be verified in the consuming application,
including its validators and infrastructure implementations.

### Restore

```bash
dotnet restore
```

### Format

Build once before formatting a fresh checkout so the formatter can load the
source generator and resolve generated validators.

```bash
dotnet build --no-restore
dotnet format
```

### Build

```bash
dotnet build --configuration Release
```

### Test

```bash
dotnet test --configuration Release
```

### Pack

```bash
dotnet pack --configuration Release
```

### Continuous integration

Every pull request and push to `main` runs formatting, tests, and mandatory
SonarQube analysis. Publishing from `main` starts only after the SonarQube
Quality Gate succeeds.

## Project Structure

```text
.
├── src/
│   ├── Generators/
│   │   ├── PANiXiDA.Core.Application.Analyzers/
│   │   ├── PANiXiDA.Core.Application.CodeFixes/
│   │   ├── PANiXiDA.Core.Application.Shared/
│   │   └── PANiXiDA.Core.Application.SourceGenerators/
│   └── PANiXiDA.Core.Application/
├── tests/
│   ├── Generators/
│   │   ├── PANiXiDA.Core.Application.Analyzers.UnitTests/
│   │   ├── PANiXiDA.Core.Application.CodeFixes.UnitTests/
│   │   └── PANiXiDA.Core.Application.SourceGenerators.UnitTests/
│   └── PANiXiDA.Core.Application.UnitTests/
├── Directory.Build.props
├── Directory.Build.targets
├── Directory.Packages.props
├── global.json
├── version.json
├── icon.png
├── LICENSE
└── README.md
```

## License

This project is licensed under the Apache-2.0 license. See the [LICENSE](LICENSE) file for details.
