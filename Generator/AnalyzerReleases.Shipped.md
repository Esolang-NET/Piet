## Release 0.1.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|--------------------
PT0001 | Piet | Error | Invalid image path parameter
PT0002 | Piet | Error | Unsupported return type
PT0003 | Piet | Error | Unsupported parameter type
PT0004 | Piet | Error | Duplicate parameter type
PT0005 | Piet | Error | Image file not found
PT0006 | Piet | Error | Invalid image format
PT0007 | Piet | Error | Required output interface not provided
PT0008 | Piet | Error | Required input interface not provided

## Release 1.0.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|--------------------
PT0009 | Piet | Error | Duplicate image path mapping
PT0010 | Piet | Hidden | Input interface provided but not required
PT0011 | Piet | Error | Return type and output parameter conflict
PT0012 | Piet | Warning | Language version may be too low

## Release 1.1.1.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|--------------------
PT0007 | Piet | Hidden | Required output interface not provided
PT0008 | Piet | Hidden | Required input interface not provided

## Release 2.0.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|--------------------
PT0013 | Piet | Error | Method must be partial

## Release 4.0.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|---------
PT0014  | Piet     | Error    | Invalid data URL.
PT0015  | Piet     | Warning  | Invalid codel size specification.
PT0016  | Piet     | Warning  | Invalid language specification.
PT0017  | Piet     | Hidden   | Output interface provided but not required.

### Changed Rules

Rule ID | New Category | New Severity | Old Category | Old Severity | Notes
--------|--------------|--------------|--------------|--------------|-------
PT0009  | Piet         | Warning      | Piet         | Error        | Duplicate image path mapping.

## Release 4.1.1.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|---------
PT0018 | Piet | Error | Containing type must be partial.
