"""Vytvorí anonymizované ukážkové dáta v samples/ (fiktívne pracovisko, žiadne skutočné údaje).

python3 tools/make_samples.py
"""
import os
from pptx import Presentation
from pptx.util import Inches, Pt
from pptx.dml.color import RGBColor

ROOT = os.path.join(os.path.dirname(__file__), "..", "samples", "acekarna")
SITE = "Diagnostické centrum Lipa (fiktívne)"


def slide(prs, title, body, bg=RGBColor(0x0B, 0x3D, 0x7A)):
    s = prs.slides.add_slide(prs.slide_layouts[6])
    s.background.fill.solid()
    s.background.fill.fore_color.rgb = bg
    for text, top, size in ((title, 1.0, 54), (body, 3.0, 32)):
        tb = s.shapes.add_textbox(Inches(0.8), Inches(top), Inches(14.4), Inches(2))
        tb.text_frame.word_wrap = True
        p = tb.text_frame.paragraphs[0]
        p.text = text
        p.font.size = Pt(size)
        p.font.color.rgb = RGBColor(0xFF, 0xFF, 0xFF)
    return s


def ticker(s, text="%STAPRO%"):
    tb = s.shapes.add_textbox(Inches(0.5), Inches(7.6), Inches(15), Inches(0.8))
    p = tb.text_frame.paragraphs[0]
    p.text = text
    p.font.size = Pt(24)
    p.font.color.rgb = RGBColor(0xFF, 0xE0, 0x82)


def new():
    prs = Presentation()
    prs.slide_width, prs.slide_height = Inches(16), Inches(9)
    return prs


# slučka oznamov (ako Presentace1)
prs = new()
for t, b in [
    (SITE, "Vitajte. Po vyvolaní čísla prosím pristúpte k označeným dverám."),
    ("Pred vyšetrením", "Odložte prosím kovové predmety, hodinky a platobné karty."),
    ("Ordinačné hodiny", "Po – Pi 7:00 – 19:00\nwww.example.org"),
]:
    ticker(slide(prs, t, b))
prs.save(os.path.join(ROOT, "prezentace", "oznamy.pptx"))

# šablóna vyvolania (ako Presentace2)
prs = new()
s = slide(prs, "Pacient číslo", "")
tb = s.shapes.add_textbox(Inches(0.8), Inches(2.4), Inches(14.4), Inches(4))
p = tb.text_frame.paragraphs[0]
p.text = "%CISPAC%"
p.font.size = Pt(220)
p.font.bold = True
p.font.color.rgb = RGBColor(0xFF, 0xFF, 0xFF)
tb = s.shapes.add_textbox(Inches(0.8), Inches(7.4), Inches(14.4), Inches(1))
tb.text_frame.paragraphs[0].text = "dvere %DVERE%   ·   %DATUM% %CAS%"
tb.text_frame.paragraphs[0].font.size = Pt(36)
tb.text_frame.paragraphs[0].font.color.rgb = RGBColor(0xFF, 0xFF, 0xFF)
s2 = slide(prs, "Posledné volania", "%INFO%\n%INFO1%\n%INFO2%")
prs.save(os.path.join(ROOT, "prezentace", "vyvolanie.pptx"))

# CEKARNA.INI v rovnakom tvare ako pôvodný (windows-1250)
ini = (
    "[CEKARNA]\r\n"
    "Presentace1=prezentace\\oznamy.pptx\r\n"
    "Presentace2=prezentace\\vyvolanie.pptx\r\n"
    "Adresar=C:\\acekarna\\pacienti\r\n"
    "Pripona=xml\r\n"
    "Interval=3\r\n"
    "Doba=5\r\n"
    "Radky=3\r\n"
    "Expirace=60\r\n"
)
with open(os.path.join(ROOT, "CEKARNA.INI"), "wb") as f:
    f.write(ini.encode("cp1250"))

# správy z NIS: len poradové čísla (žiadne mená), dvere 1 a 2
for i, (door, label, no) in enumerate([(1, "1", 101), (1, "1", 102), (2, "Ambulancia č. 2", 103), (1, "1", 104)]):
    xml = (
        '<?xml version="1.0" encoding="windows-1250"?>\r\n<CEKARNA>\r\n'
        f"  <CISLOPACIENTA>{no}</CISLOPACIENTA>\r\n  <DVEREID>{door}</DVEREID>\r\n  <DVERE>{label}</DVERE>\r\n</CEKARNA>\r\n"
    )
    name = f"20260101_0800{i:02d}_{door}_{no}.xml"
    with open(os.path.join(ROOT, "pacienti", name), "wb") as f:
        f.write(xml.encode("cp1250"))
print("hotovo:", os.path.abspath(ROOT))
