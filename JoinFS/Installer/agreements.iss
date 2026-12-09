[Files]
; (This file is included in the middle of JoinFS.iss's [Code]: it must start with a section header.)
; The agreements Setup asks for after the license, one page each (docs/installer/installer-plan.md §4.1).
; None yet: the data-collection agreement is the first planned one.
;
; To add one:
;   1. Put its text, as RTF, next to this file.
;   2. Ship it: a [Files] line below. JoinFS reads it from {app}\agreements, because on an install for everyone only the
;      user who ran Setup saw the page; the app asks the others.
;   3. Declare it: an AddAgreement line in DeclareAgreements below. Raise its version whenever its text changes, so that
;      users who accepted an older text are asked again.
; Setup records each user's answer in HKCU\Software\JoinFS\Agreements: the value named after the id holds the version
; accepted, or "declined:<version>" when an optional one was declined.
;
; Compile with /DAgreementsDemo to see how a page looks, with the license as a stand-in text.
; Source: "data-collection.rtf"; DestDir: "{app}\agreements"; Flags: ignoreversion

[Code]
procedure DeclareAgreements;
begin
  // AddAgreement(Id, Version, FileName, Title, Description, Required)
  // AddAgreement('data-collection', '1', 'data-collection.rtf', 'Data collection', 'Please read how JoinFS collects data.', False);
#ifdef AgreementsDemo
  AddAgreement('demo', '1', 'license.rtf', 'Demo agreement', 'A stand-in page, compiled with /DAgreementsDemo.', False);
#endif
end;
