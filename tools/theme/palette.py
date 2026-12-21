import json, sys
d = json.load(open(sys.argv[1])); outdir = sys.argv[2]
def argb(hx, a=1.0): return '#%02X%s' % (round(a * 255), hx[1:])
fluent = {  # Fluent theme keys re-pointed at the daisyUI palette so built-in controls (menus, scrollbars) match.
 'AccentFillColorDefaultBrush': 'Primary', 'AccentFillColorSecondaryBrush': 'PrimaryHover', 'AccentFillColorTertiaryBrush': 'PrimaryPressed',
 'AccentTextFillColorPrimaryBrush': 'PrimaryText', 'AccentTextFillColorSecondaryBrush': 'PrimaryText', 'AccentTextFillColorTertiaryBrush': 'PrimaryText',
 'TextOnAccentFillColorPrimaryBrush': 'PrimaryContent', 'TextOnAccentFillColorSecondaryBrush': 'PrimaryContent',
 'TextFillColorPrimaryBrush': 'BaseContent', 'TextFillColorSecondaryBrush': 'BaseContentMuted', 'TextFillColorTertiaryBrush': 'BaseContentFaint',
 'TextFillColorDisabledBrush': 'DisabledText', 'ApplicationBackgroundBrush': 'Base200',
 'CardBackgroundFillColorDefaultBrush': 'Base100', 'CardStrokeColorDefaultBrush': 'Base300',
 'SolidBackgroundFillColorBaseBrush': 'Base100', 'SolidBackgroundFillColorTertiaryBrush': 'Base300',
 'DividerStrokeColorDefaultBrush': 'Base300',
}
for name, c in d.items():
    c = dict(c)
    c['PrimaryText'] = c['Primary'] if name == 'Light' else c['PrimarySoftText']
    if name == 'Dark': c['PrimaryText'] = '#7FB0FF'
    lines = ['<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
             '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
             f'    <!-- daisyUI theme "returnlabel-{name.lower()}": blue primary and red-orange accent taken from the app icon.',
             '         Generated from oklch values (tools/theme/palette.py); edit the generator rather than this file. -->']
    for k, v in c.items():
        lines.append(f'    <Color x:Key="D.{k}.Color">{v}</Color>')
    for k, v in c.items():
        lines.append(f'    <SolidColorBrush x:Key="D.{k}" Color="{v}" />')
    # translucent helpers
    bc = c['BaseContent']
    for k, a in [('BaseContent10', .10), ('BaseContent20', .20), ('BaseContent50', .50)]:
        lines.append(f'    <SolidColorBrush x:Key="D.{k}" Color="{argb(bc, a)}" />')
    lines.append(f'    <SolidColorBrush x:Key="D.Scrim" Color="{argb("#000000", .07)}" />')
    for fk, dk in fluent.items():
        lines.append(f'    <SolidColorBrush x:Key="{fk}" Color="{c[dk]}" />')
    lines.append(f'    <Color x:Key="SystemAccentColor">{c["Primary"]}</Color>')
    lines.append('</ResourceDictionary>')
    open(f'{outdir}/Daisy.{name}.xaml', 'w').write('\n'.join(lines) + '\n')
