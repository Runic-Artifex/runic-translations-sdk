# RAMF2 v5 project fixture

`rax.json` keeps project schema v1 and resource syntax `ramf2-v1`. Tests compile
through the typed `Ramf2ExecutionV2` compiler entry point.

The English and German messages share caller and functional-slot contracts but
use different selector trees and may omit source inputs. Both preserve formatted
local aliases and exact typed values. `expected-contract.json` records sorted
canonical keys. Compiler tests also assert normalized caller types, slot kinds,
content locales, deterministic hashes and execution through the typed .NET
runtime without a v4 conversion.

This fixture complements the message-level semantic-v5 corpus. It exercises
generated modules and external locale packs internally; profile-aware host
activation and installed-package evidence are tested separately.
