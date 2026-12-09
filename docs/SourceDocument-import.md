# Source Document import

## Logging

- Always include file path when logging.

- The Transcations file should always be ignored, log as Debug

- Files that are outside the correct path of a Source Document should be ignored, log as Warning.

- Incorrectly named subfolders should be logged as Error

- New Source Documents found should be logged as Information

- Deleted and Moved/Changed documents should be logged as Warning

## Folder structure

Every SourceDocument should be placed inside a subfolder of the SourceDocumentsFolder named "yyyy-mm", example: "2026-07". Subfolders deeper down should be included no matter their name.

The Transcations file are placed in the SourceDocumentsFolder root, this file should be ignored.

Incorrectly named folders should be ignored. Log as Error.

Example folder structure:
```
SourceDocumentsFolder/
├── 2024-12/
│   ├── 2024-12-02 Faktura FLY Pensionsplan.JPG
│   ├── 2024-12-09 Pyttemjuk G096932665_Invoice.pdf
│   └── 2024-12-12 Skatteverket - Betalningssammanstallning
├── 2025-02/
│   ├── Removed/
│   │   └── 2025-02-09 Pyttestor G096932665_Invoice.pdf
│   ├── 2025-02-12 Pyttemjuk G096932665_Invoice.pdf
│   └── 2025-02-23 Lönebesked.pdf
```

## File name parsing

The file name begins with FileNameDate in the format "yyyy-mm-dd" followed by a space and then Description all the way to the file extension.

## File identification

Generate SHA256 hash of the file content for all files. This will be used to identify potentially moves of files while the app is offline.

## Matching by name

When checking for a match use FileSubPath. 

## Matching by hash

When a file has no name match, FileHash is used to recognise it as an existing SourceDocument that has been moved or re-added. Candidates are considered in this order:

1. A SourceDocument that is `RemovedFromDisk` or `Removed`.
2. A SourceDocument whose recorded `FileSubPath` no longer exists on disk (moved while the app was offline).

A move is not a removal: the matched SourceDocument keeps its identity (and any linked Transactions), `FileSubPath`, `FileNameDate`, `Description` and file metadata are updated, and the status is restored:

- `RemovedFromDisk` → `Active` if `Amount` or `CcyAmount` is set, otherwise `New`
- Any other live status (`New`, `Active`, `Changed`) is kept as-is
- `Removed` (confirmed by the user) → `Revived`

Only `Removed` SourceDocuments that reappear end up as `Revived`. `Changed` and `Revived` SourceDocuments must be acknowledged by the user in the UI, which resets them to `Active` (if an amount is set) or `New`.

If the hash matches a SourceDocument whose file still exists on disk, the file is treated as a copy and a new SourceDocument is added.

## First time scan

Parse the SourceDocumentsFolder and add all identified SourceDocuments to the App:
- Id               = new guid
- FileSubPath      = sub path of the file relative to SourceDocumentsFolder
- FileHash         = calculate SHA256 hash from file content
- FileNameDate     = as parsed
- Description      = as parsed
- Amount           = null
- Ccy              = null
- CcyAmount        = null
- Status           = `New`
- FileCreatedDate  = from file metadata
- FileModifiedDate = from file metadata

## Second time scan

Parse the SourceDocumentsFolder and for every file that match by name an existing SourceDocument in the App:
1. note: As we get a match we know that FileNameDate and Description has not changed.
1. Match the files hash with the existing SourceDocument hash:
   - Match: Nothing has changed. If file Created- or Modified metadata has changed then update these
   - Not match: The file has changed, update:
      - FileHash     = new hash
      - Status       = `Changed`
      - If file Created- or Modified metadata has changed then update these

For every file that doesn't match by name any existing SourceDocument in the App, try __Matching by hash__ above; if there is no hash match either, add a new SourceDocument, see __First time scan__ above.

For every SourceDocument in the App that was not present during the scan:

1. The SourceDocument has been deleted from the disk or moved to outside of the SourceDocumentsFolder, update the SourceDocument:
- Status = `RemovedFromDisk`
