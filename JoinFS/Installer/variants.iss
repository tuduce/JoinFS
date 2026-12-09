; What differs between the installers of the variants (docs/installer/installer-plan.md §4.1).
;
; AppGuid: Inno Setup recognises an installed copy by it and upgrades it in place. New GUIDs in 26.9, one per variant;
;   never change them, or Setup no longer finds what it installed before.
; Arch: x86 for the variants that load the 32-bit SimConnect, x64 otherwise.
; OldUpgradeCodes: the MSIs that installed this variant before (§2): the WiX installer (25.x to 26.8), then the Visual
;   Studio setup projects (3.2.x). Setup removes them first. Comma-separated.

#if Variant == "FS2024"
  #define AppGuid "CDF05F57-3B79-4E02-843A-07AC8FD33B8E"
  #define Arch "x64"
  #define OldUpgradeCodes "{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F60},{5E0660E2-5CE4-46C1-97C3-3AFBB78A144C}"
#elif Variant == "FS2020"
  #define AppGuid "26BA8DD7-4D93-4270-9ED5-29CA5FB56407"
  #define Arch "x64"
  #define OldUpgradeCodes "{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F61},{9226B045-1141-430D-BA84-94EA7E1BCD14}"
#elif Variant == "FSX"
  #define AppGuid "B323F721-CB61-4615-BC3D-22E155E0DD77"
  #define Arch "x86"
  #define OldUpgradeCodes "{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F62}"
#elif Variant == "P3D"
  #define AppGuid "48A38FFF-7F62-40DC-8FCD-80975479E25E"
  #define Arch "x86"
  #define OldUpgradeCodes "{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F63},{43E7E556-003F-4D19-B4A9-6C7A4D363A16}"
#elif Variant == "XPLANE"
  #define AppGuid "6C6559DC-05CA-463C-A6BD-BD6F5CD336E6"
  #define Arch "x64"
  #define OldUpgradeCodes "{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F64}"
#else
  #error Variant must be FS2024, FS2020, FSX, P3D or XPLANE (CONSOLE ships as a zip)
#endif
