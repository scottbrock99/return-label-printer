import math, sys
def oklch_to_oklab(L,C,h): return (L, C*math.cos(math.radians(h)), C*math.sin(math.radians(h)))
def oklab_to_lin(L,a,b):
    l_=L+0.3963377774*a+0.2158037573*b; m_=L-0.1055613458*a-0.0638541728*b; s_=L-0.0894841775*a-1.2914855480*b
    l,m,s=l_**3,m_**3,s_**3
    return (4.0767416621*l-3.3077115913*m+0.2309699292*s,-1.2684380046*l+2.6097574011*m-0.3413193965*s,-0.0041960863*l-0.7034186147*m+1.7076147010*s)
def lin_to_oklab(r,g,b):
    l=0.4122214708*r+0.5363325363*g+0.0514459929*b; m=0.2119034982*r+0.6806995451*g+0.1073969566*b; s=0.0883024619*r+0.2817188376*g+0.6299787005*b
    l_,m_,s_=[math.copysign(abs(x)**(1/3),x) for x in (l,m,s)]
    return (0.2104542553*l_+0.7936177850*m_-0.0040720468*s_,1.9779984951*l_-2.4285922050*m_+0.4505937099*s_,0.0259040371*l_+0.7827717662*m_-0.8086757660*s_)
def enc(x): x=min(1,max(0,x)); return 12.92*x if x<=0.0031308 else 1.055*x**(1/2.4)-0.055
def dec(x): return x/12.92 if x<=0.04045 else ((x+0.055)/1.055)**2.4
def hexrgb(lin): return '#%02X%02X%02X'%tuple(round(enc(c)*255) for c in lin)
def ok(s):  # "L% C h"
    L,C,h=s.split(); return oklch_to_oklab(float(L.rstrip('%'))/100,float(C),float(h))
def lab_hex(lab): return hexrgb(oklab_to_lin(*lab))
def hex_lab(hx): return lin_to_oklab(*[dec(int(hx[i:i+2],16)/255) for i in (1,3,5)])
def mix(a,b,t): return tuple(x*(1-t)+y*t for x,y in zip(a,b))  # t = share of b
BLACK=(0,0,0); 
themes={
 'Light':{
  'Base100':'100% 0 0','Base200':'97.5% 0.006 255','Base300':'93.5% 0.012 255','BaseContent':'24% 0.03 260',
  'Primary':'53% 0.2 259','PrimaryContent':'98% 0.01 255',
  'Secondary':'67% 0.2 31','SecondaryContent':'22% 0.07 30',
  'Accent':'67% 0.2 31','AccentContent':'22% 0.07 30',
  'Neutral':'24% 0.03 260','NeutralContent':'95% 0.01 255',
  'Info':'74% 0.16 232.661','InfoContent':'29% 0.066 243.157',
  'Success':'76% 0.177 163.223','SuccessContent':'37% 0.077 168.94',
  'Warning':'82% 0.189 84.429','WarningContent':'41% 0.112 45.904',
  'Error':'71% 0.194 13.428','ErrorContent':'27% 0.105 12.094'},
 'Dark':{
  'Base100':'23% 0.02 260','Base200':'20% 0.018 260','Base300':'17% 0.016 260','BaseContent':'93% 0.012 255',
  'Primary':'62% 0.18 259','PrimaryContent':'98% 0.01 255',
  'Secondary':'70% 0.18 31','SecondaryContent':'20% 0.06 30',
  'Accent':'70% 0.18 31','AccentContent':'20% 0.06 30',
  'Neutral':'14% 0.015 260','NeutralContent':'92% 0.01 255',
  'Info':'74% 0.16 232.661','InfoContent':'29% 0.066 243.157',
  'Success':'76% 0.177 163.223','SuccessContent':'37% 0.077 168.94',
  'Warning':'82% 0.189 84.429','WarningContent':'41% 0.112 45.904',
  'Error':'71% 0.194 13.428','ErrorContent':'27% 0.105 12.094'}}
out={}
for name,t in themes.items():
    labs={k:ok(v) for k,v in t.items()}
    c={k:lab_hex(v) for k,v in labs.items()}
    b100=labs['Base100']; bc=labs['BaseContent']
    for k in ['Base200','Primary','Secondary','Neutral','Error']:
        c[k+'Hover']=lab_hex(mix(labs[k],BLACK,0.07)); c[k+'Pressed']=lab_hex(mix(labs[k],BLACK,0.05)); c[k+'Border']=lab_hex(mix(labs[k],BLACK,0.05))
    for k in ['Info','Success','Warning','Error','Primary','Accent']:
        # daisy soft: 8% color on base-100, border 10%; text uses the color itself (dark-enough variant in light)
        c[k+'Soft']=lab_hex(mix(b100,labs[k],0.08 if name=='Light' else 0.14)); c[k+'SoftBorder']=lab_hex(mix(b100,labs[k],0.22 if name=='Light' else 0.30))
        txt = mix(labs[k],BLACK,0.35) if name=='Light' else labs[k]
        c[k+'SoftText']=lab_hex(txt)
    c['BaseContentMuted']=lab_hex(mix(b100,bc,0.62))
    c['BaseContentFaint']=lab_hex(mix(b100,bc,0.40))
    c['FieldBorder']=lab_hex(mix(b100,bc,0.20))
    c['Disabled']=lab_hex(mix(b100,bc,0.10))
    c['DisabledText']=lab_hex(mix(b100,bc,0.35))
    c['Canvas']=lab_hex(mix(labs['Base300'],BLACK,0.0))
    out[name]=c
import json; print(json.dumps(out,indent=1))
