import math, re, sys

def oklch_to_hex(L, C, h, alpha=None):
    a = C*math.cos(math.radians(h)); b = C*math.sin(math.radians(h))
    l_ = L + 0.3963377774*a + 0.2158037573*b
    m_ = L - 0.1055613458*a - 0.0638541728*b
    s_ = L - 0.0894841775*a - 1.2914855480*b
    l, m, s = l_**3, m_**3, s_**3
    r = +4.0767416621*l - 3.3077115913*m + 0.2309699292*s
    g = -1.2684380046*l + 2.6097574011*m - 0.3413193965*s
    bl = -0.0041960863*l - 0.7034186147*m + 1.7076147010*s
    def enc(x):
        x = max(0.0, min(1.0, x))
        return 12.92*x if x <= 0.0031308 else 1.055*(x**(1/2.4)) - 0.055
    rgb = [round(enc(v)*255) for v in (r, g, bl)]
    hx = ''.join('%02X' % v for v in rgb)
    if alpha is not None:
        return '#%02X%s' % (round(alpha*255), hx)
    return '#' + hx

# name, light value, dark value. No dark value: the token is the same in both themes.
T = [
 ('# Surfaces', None),
 ('AppBackground', 'oklch(0.88 0.006 250)', 'oklch(0.16 0.008 250)'),
 ('Surface', '#fff', 'oklch(0.24 0.01 250)'),
 ('SurfaceStrip', 'oklch(0.97 0.003 250)', 'oklch(0.21 0.01 250)'),
 ('SurfaceHeader', 'oklch(0.96 0.003 250)', 'oklch(0.28 0.01 250)'),
 ('SurfaceExpanded', 'oklch(0.97 0.003 250)', 'oklch(0.265 0.01 250)'),
 ('SurfaceHover', 'oklch(0.98 0.002 250)', 'oklch(0.28 0.01 250)'),
 ('SurfaceSelected', 'oklch(0.94 0.03 235)', 'oklch(0.36 0.06 235)'),
 ('SurfaceControlHover', 'oklch(0.94 0.003 250)', 'oklch(0.31 0.01 250)'),
 ('SurfaceTracked', 'oklch(0.95 0.06 85)', 'oklch(0.37 0.06 85)'),
 ('SurfaceTitleHover', 'oklch(0.9 0.005 250)', 'oklch(0.35 0.012 250)'),
 ('SurfaceCloseHover', 'oklch(0.93 0.1 25)', 'oklch(0.45 0.13 25)'),
 ('Scrim', 'oklch(0.2 0.01 250 / 0.45)', 'oklch(0.1 0.01 250 / 0.6)'),
 ('ScrimOnboarding', 'oklch(0.2 0.01 250 / 0.5)', 'oklch(0.1 0.01 250 / 0.65)'),
 ('# Sidebar', None),
 ('SidebarBackground', 'oklch(0.20 0.015 255)'),
 ('SidebarActive', 'oklch(0.27 0.02 255)'),
 ('SidebarBorder', 'oklch(0.30 0.015 255)'),
 ('SidebarText', 'oklch(0.92 0.005 255)'),
 ('SidebarNavText', 'oklch(0.75 0.01 255)'),
 ('SidebarMuted', 'oklch(0.6 0.01 255)'),
 ('SidebarMutedHover', 'oklch(0.85 0.01 255)'),
 ('SidebarMothBody', 'oklch(0.55 0.02 255)'),
 ('# Text', None),
 ('Text', 'oklch(0.22 0.01 250)', 'oklch(0.92 0.005 250)'),
 ('TextStrong', 'oklch(0.2 0.01 250)', 'oklch(0.96 0.004 250)'),
 ('Text2', 'oklch(0.4 0.01 250)', 'oklch(0.84 0.007 250)'),
 ('Text3', 'oklch(0.45 0.01 250)', 'oklch(0.8 0.008 250)'),
 ('Muted', 'oklch(0.5 0.01 250)', 'oklch(0.76 0.01 250)'),
 ('Muted2', 'oklch(0.55 0.01 250)', 'oklch(0.72 0.01 250)'),
 ('Faint', 'oklch(0.6 0.01 250)', 'oklch(0.66 0.01 250)'),
 ('Disabled', 'oklch(0.65 0.005 250)', 'oklch(0.57 0.008 250)'),
 ('# Borders', None),
 ('BorderCard', 'oklch(0.9 0.005 250)', 'oklch(0.34 0.012 250)'),
 ('BorderHeader', 'oklch(0.92 0.005 250)', 'oklch(0.33 0.012 250)'),
 ('BorderInput', 'oklch(0.88 0.005 250)', 'oklch(0.43 0.012 250)'),
 ('BorderButton', 'oklch(0.85 0.005 250)', 'oklch(0.45 0.012 250)'),
 ('BorderSoft', 'oklch(0.94 0.003 250)', 'oklch(0.31 0.01 250)'),
 ('BorderRow', 'oklch(0.93 0.003 250)', 'oklch(0.31 0.01 250)'),
 ('BorderTransport', 'oklch(0.75 0.01 250)', 'oklch(0.55 0.01 250)'),
 ('Connector', 'oklch(0.65 0.01 250)', 'oklch(0.55 0.01 250)'),
 ('Scrollbar', 'oklch(0.75 0.01 250)', 'oklch(0.55 0.01 250)'),
 ('# Accent and semantic', None),
 ('Accent', 'oklch(0.62 0.14 235)'),
 ('AccentHover', 'oklch(0.57 0.14 235)'),
 ('AccentPressed', 'oklch(0.52 0.14 235)'),
 ('AccentLink', 'oklch(0.5 0.14 235)', 'oklch(0.76 0.12 235)'),
 ('AccentLinkStrong', 'oklch(0.55 0.16 235)', 'oklch(0.8 0.12 235)'),
 ('AccentTint', 'oklch(0.93 0.04 235)', 'oklch(0.35 0.06 235)'),
 ('AccentChip', 'oklch(0.93 0.05 235)', 'oklch(0.36 0.07 235)'),
 ('AccentChipText', 'oklch(0.35 0.12 235)', 'oklch(0.9 0.05 235)'),
 ('AccentChipBorder', 'oklch(0.8 0.08 235)', 'oklch(0.52 0.09 235)'),
 ('AccentDot', 'oklch(0.55 0.16 235)', 'oklch(0.72 0.14 235)'),
 ('DotOff', 'oklch(0.8 0.005 250)', 'oklch(0.5 0.008 250)'),
 ('ButtonDisabledBg', 'oklch(0.9 0.005 250)', 'oklch(0.3 0.008 250)'),
 ('ButtonDisabledText', 'oklch(0.6 0.005 250)', 'oklch(0.6 0.008 250)'),
 ('Positive', 'oklch(0.5 0.14 145)', 'oklch(0.76 0.15 145)'),
 ('PositiveFill', 'oklch(0.5 0.14 145)'),
 ('Danger', 'oklch(0.55 0.15 25)', 'oklch(0.73 0.14 25)'),
 ('DangerTint', 'oklch(0.95 0.03 25)', 'oklch(0.33 0.07 25)'),
 ('DangerText', 'oklch(0.4 0.14 25)', 'oklch(0.88 0.06 25)'),
 ('Warning', 'oklch(0.6 0.15 40)', 'oklch(0.76 0.13 50)'),
 ('Unread', 'oklch(0.6 0.2 25)', 'oklch(0.66 0.2 25)'),
 ('Recording', 'oklch(0.55 0.2 25)', 'oklch(0.66 0.2 25)'),
 ('Overdub', 'oklch(0.7 0.14 55)'),
 ('LabelYellow', 'oklch(0.85 0.17 90)'),
 ('# Connection states', None),
 ('DisconnectedDot', 'oklch(0.65 0.01 250)', 'oklch(0.6 0.01 250)'),
 ('DisconnectedBg', 'oklch(0.93 0.005 250)', 'oklch(0.35 0.01 250)'),
 ('DisconnectedText', 'oklch(0.42 0.01 250)', 'oklch(0.84 0.008 250)'),
 ('ConnectingDot', 'oklch(0.75 0.15 70)'),
 ('ConnectingBg', 'oklch(0.95 0.05 70)', 'oklch(0.38 0.07 70)'),
 ('ConnectingText', 'oklch(0.42 0.12 70)', 'oklch(0.91 0.07 75)'),
 ('ConnectedDot', 'oklch(0.6 0.16 145)', 'oklch(0.7 0.16 145)'),
 ('ConnectedBg', 'oklch(0.93 0.06 145)', 'oklch(0.38 0.08 145)'),
 ('ConnectedText', 'oklch(0.32 0.09 145)', 'oklch(0.92 0.07 145)'),
 ('# Monitor console', None),
 ('ConsoleBackground', 'oklch(0.16 0.005 250)'),
 ('ConsoleText', 'oklch(0.85 0.01 145)'),
 ('# Home map: the shade lies over the tiles, which are bright whatever the theme', None),
 ('MapGround', 'oklch(0.91 0.01 240)', 'oklch(0.38 0.012 250)'),
 ('MapShade', 'oklch(0.15 0.01 250 / 0)', 'oklch(0.15 0.01 250 / 0.35)'),
 ('MapHint', 'oklch(0.48 0.03 250)', 'oklch(0.8 0.008 250)'),
 ('MapLabelBackground', 'oklch(1 0 0 / 0.9)', 'oklch(0.24 0.01 250 / 0.9)'),
 ('MapLabelText', 'oklch(0.28 0.025 250)', 'oklch(0.92 0.005 250)'),
 ('MapCredit', 'oklch(1 0 0 / 0.8)', 'oklch(0.24 0.01 250 / 0.85)'),
]

# Fluent's own input colours, pointed at the tokens. They are written into each theme, so they change with it.
FLUENT = [
 ('TextControlBorderBrush', 'BorderInput'),
 ('TextControlBorderBrushPointerOver', 'BorderButton'),
 ('TextControlBorderBrushFocused', 'Accent'),
 ('TextControlBackground', 'Surface'),
 ('TextControlBackgroundPointerOver', 'Surface'),
 ('TextControlBackgroundFocused', 'Surface'),
 ('ComboBoxBorderBrush', 'BorderInput'),
 ('ComboBoxBorderBrushPointerOver', 'BorderButton'),
 ('ComboBoxBorderBrushFocused', 'Accent'),
 ('ComboBoxBackground', 'Surface'),
 ('ComboBoxBackgroundPointerOver', 'Surface'),
 # The picker's placeholder is a joined hub's name, so it reads like a selection, not like a hint.
 ('ComboBoxPlaceHolderForeground', 'Text'),
 ('ComboBoxPlaceHolderForegroundFocused', 'Text'),
]

# name -> css, per theme
SHADOWS = [
 ('ModalShadow', '0 20 50 -10', 'oklch(0.2 0.01 250 / 0.4)', 'oklch(0 0 0 / 0.7)'),
 ('ShellShadow', '0 24 60 -12', 'oklch(0.2 0.01 250 / 0.35)', 'oklch(0 0 0 / 0.6)'),
]

pat = re.compile(r'oklch\(\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*(?:/\s*([\d.]+))?\s*\)')

def to_hex(css):
    if css == '#fff':
        return '#FFFFFF'
    L, C, h, a = pat.fullmatch(css).groups()
    return oklch_to_hex(float(L), float(C), float(h), float(a) if a else None)

def theme(key, column):
    """One theme's dictionary. column: 1 for the light values, 2 for the dark ones."""
    lines = ['    <ResourceDictionary x:Key="%s">' % key]
    values = {}
    for row in T:
        if row[1] is None:
            lines += ['', '      <!-- %s -->' % row[0][2:]]
            continue
        css = values[row[0]] = row[min(column, len(row) - 1)]
        lines.append('      <SolidColorBrush x:Key="%sBrush" Color="%s" /> <!-- %s -->' % (row[0], to_hex(css), css))
    lines += ['', "      <!-- Fluent's input colours, pointed at the design's borders and accent -->"]
    for name, token in FLUENT:
        lines.append('      <SolidColorBrush x:Key="%s" Color="%s" /> <!-- %s -->' % (name, to_hex(values[token]), token))
    lines += ['', '      <!-- Shadows: modals and cards, the shell -->']
    for row in SHADOWS:
        lines.append('      <BoxShadows x:Key="%s">%s %s</BoxShadows> <!-- %s -->' % (row[0], row[1], to_hex(row[column + 1]), row[column + 1]))
    lines.append('    </ResourceDictionary>')
    return lines

out = []
out.append('<ResourceDictionary xmlns="https://github.com/avaloniaui"')
out.append('                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">')
out.append('  <!-- GENERATED by JoinFS.UI/util/gen_tokens.py. The light values are those of docs/ui/design-handoff; the dark ones are our own.')
out.append('       Avalonia cannot parse oklch(), so each token holds the sRGB hex and keeps the design value in its comment.')
out.append('       Edit the oklch value in the table in gen_tokens.py and regenerate, so the two never drift apart.')
out.append('       The tokens change with the theme: use them with DynamicResource. -->')
out.append('  <ResourceDictionary.ThemeDictionaries>')
out += theme('Light', 1)
out.append('')
out += theme('Dark', 2)
out.append('  </ResourceDictionary.ThemeDictionaries>')
out.append('</ResourceDictionary>')
open(sys.argv[1], 'w', encoding='utf-8', newline='\r\n').write('\n'.join(out) + '\n')
print('ok', len(T))
