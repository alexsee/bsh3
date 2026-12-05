; Unshipped analyzer release

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
BSH0001 | Correctness | Error | Observe asynchronous completion
BSH0002 | Correctness | Error | Use Task.Run for asynchronous delegates
BSH0003 | Correctness | Error | Use task-returning delegates for asynchronous callbacks instead of Action
BSH0006 | Maintainability | Error | Centralize long-files storage path construction in StoragePath
