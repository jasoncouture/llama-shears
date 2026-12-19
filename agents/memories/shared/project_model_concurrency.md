---
name: Provider/model concurrency limits
description: Singleton IModelConcurrencyLimiter caps in-flight PromptAsync streams and EmbedAsync calls per provider and per model; config under Providers:<name>
type: project
---

`ILanguageModel` from DI is always a `ConcurrencyLimitedLanguageModel` around the provider's model. The lease is held for the whole response stream (first `MoveNextAsync` to enumerator dispose), not just the HTTP call.

- Config: `Providers:<name>:MaxConcurrent` and `Providers:<name>:ModelLimits[] { Model, MaxConcurrent }`. Bound as `ProviderConcurrencyOptions` (a case-insensitive dictionary over the whole `Providers` section; other keys are ignored). `0`/unset = unlimited. Negative values or a blank `Model` fail `ValidateOnStart`.
- `ModelLimits` is a list because model names contain `:` (the config key separator). Do not turn it into a map.
- Acquire order is model then provider, FIFO (`SemaphoreSlim`). Cancelling while queued releases the model slot already taken.
- Limits are host-level, not per-agent: the slots are shared across agents. A reload swaps in a new gate for new requests; holders release on the old one.
- Embeddings go through the same limiter: `SqliteMemoryService` wraps the factory's `IEmbeddingModel` in `ConcurrencyLimitedEmbeddingModel` (slot held for one `EmbedAsync`). Same provider = same provider slots as chat. Nothing embeds while holding a chat slot (tool calls run after the stream ends), so a limit of 1 cannot deadlock.
