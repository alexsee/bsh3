; Unshipped analyzer release

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
BSH0001 | Correctness | Error | Observe asynchronous completion
BSH0002 | Correctness | Error | Use Task.Run for asynchronous delegates
BSH0003 | Correctness | Error | Use task-returning delegates for asynchronous callbacks instead of Action
BSH0004 | Correctness | Error | Use GetLocalizedOrKey or GetLocalizedOr instead of CommunityToolkit GetLocalized
BSH0005 | Architecture | Error | Do not execute SQL directly from UI shells
BSH0006 | Maintainability | Error | Centralize long-files storage path construction in StoragePath
BSH0007 | Correctness | Error | Use exact '=' instead of SQL LIKE for literal file lookups
BSH0008 | Correctness | Error | Open URLs and documents through the Windows shell
BSH0009 | Correctness | Error | Do not silently swallow every exception
BSH0010 | Architecture | Error | Do not execute SQL in job or runtime classes
BSH0011 | Architecture | Error | Do not depend on a concrete storage adapter
BSH0012 | Correctness | Error | Create a logger for the class that uses it
BSH0013 | Performance | Error | Do not wait in real time in tests
BSH0014 | Documentation | Error | Remove empty documentation tags
BSH0015 | Correctness | Error | Change temporary UI state back in a finally block
BSH0016 | Correctness | Error | Change the backup target through MediaTargetApplier
BSH0017 | Correctness | Error | Use every setting that the user can change
