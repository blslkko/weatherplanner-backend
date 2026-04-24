from __future__ import annotations

import re
import sys
from pathlib import Path
from typing import List, Tuple
from xml.sax.saxutils import escape

from reportlab.lib import colors
from reportlab.lib.enums import TA_CENTER, TA_JUSTIFY, TA_LEFT
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle, getSampleStyleSheet
from reportlab.lib.units import mm
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.cidfonts import UnicodeCIDFont
from reportlab.platypus import (
    HRFlowable,
    PageBreak,
    Paragraph,
    SimpleDocTemplate,
    Spacer,
)


SOURCE = Path(r"H:\WeatherPlanner\docs\competition\青年气象科技创新大赛-技术文档.md")
DEFAULT_OUTPUT = Path(r"H:\WeatherPlanner\docs\competition\青年气象科技创新大赛-技术文档.pdf")


def register_fonts() -> None:
    pdfmetrics.registerFont(UnicodeCIDFont("STSong-Light"))


def build_styles():
    styles = getSampleStyleSheet()
    base_font = "STSong-Light"

    return {
        "cover_title": ParagraphStyle(
            "CoverTitle",
            parent=styles["Title"],
            fontName=base_font,
            fontSize=24,
            leading=32,
            alignment=TA_CENTER,
            textColor=colors.HexColor("#0f2742"),
            spaceAfter=12,
        ),
        "cover_subtitle": ParagraphStyle(
            "CoverSubtitle",
            parent=styles["Normal"],
            fontName=base_font,
            fontSize=14,
            leading=22,
            alignment=TA_CENTER,
            textColor=colors.HexColor("#3c5068"),
            spaceAfter=10,
        ),
        "meta": ParagraphStyle(
            "Meta",
            parent=styles["Normal"],
            fontName=base_font,
            fontSize=10.5,
            leading=16,
            alignment=TA_CENTER,
            textColor=colors.HexColor("#5b6b7c"),
        ),
        "h1": ParagraphStyle(
            "Heading1CN",
            parent=styles["Heading1"],
            fontName=base_font,
            fontSize=18,
            leading=26,
            textColor=colors.HexColor("#16324f"),
            spaceBefore=12,
            spaceAfter=10,
        ),
        "h2": ParagraphStyle(
            "Heading2CN",
            parent=styles["Heading2"],
            fontName=base_font,
            fontSize=15,
            leading=22,
            textColor=colors.HexColor("#16324f"),
            spaceBefore=10,
            spaceAfter=8,
        ),
        "h3": ParagraphStyle(
            "Heading3CN",
            parent=styles["Heading3"],
            fontName=base_font,
            fontSize=12.5,
            leading=19,
            textColor=colors.HexColor("#24405e"),
            spaceBefore=8,
            spaceAfter=6,
        ),
        "h4": ParagraphStyle(
            "Heading4CN",
            parent=styles["Heading4"],
            fontName=base_font,
            fontSize=11.5,
            leading=17,
            textColor=colors.HexColor("#35506b"),
            spaceBefore=6,
            spaceAfter=5,
        ),
        "body": ParagraphStyle(
            "BodyCN",
            parent=styles["BodyText"],
            fontName=base_font,
            fontSize=11.2,
            leading=19,
            alignment=TA_JUSTIFY,
            textColor=colors.HexColor("#202833"),
            firstLineIndent=22,
            spaceAfter=8,
        ),
        "list": ParagraphStyle(
            "ListCN",
            parent=styles["BodyText"],
            fontName=base_font,
            fontSize=11.2,
            leading=19,
            alignment=TA_LEFT,
            textColor=colors.HexColor("#202833"),
            leftIndent=16,
            firstLineIndent=-12,
            spaceAfter=5,
        ),
    }


def convert_inline_markdown(text: str) -> str:
    escaped = escape(text)
    escaped = re.sub(r"`([^`]+)`", r"<font color='#0f2742'>\1</font>", escaped)
    escaped = re.sub(r"\*\*([^*]+)\*\*", r"<b>\1</b>", escaped)
    return escaped


def parse_markdown(lines: List[str]) -> Tuple[str, str, List[tuple[str, str]]]:
    cover_title = ""
    cover_subtitle = ""
    blocks: List[tuple[str, str]] = []
    paragraph_buffer: List[str] = []

    def flush_paragraph() -> None:
        if paragraph_buffer:
            text = " ".join(part.strip() for part in paragraph_buffer if part.strip())
            if text:
                blocks.append(("p", text))
            paragraph_buffer.clear()

    for raw in lines:
        line = raw.rstrip("\n")
        stripped = line.strip()

        if not stripped:
            flush_paragraph()
            continue

        if stripped.startswith("# "):
            flush_paragraph()
            if not cover_title:
                cover_title = stripped[2:].strip()
            else:
                blocks.append(("h1", stripped[2:].strip()))
            continue

        if stripped.startswith("## "):
            flush_paragraph()
            if not cover_subtitle:
                cover_subtitle = stripped[3:].strip()
            else:
                blocks.append(("h2", stripped[3:].strip()))
            continue

        if stripped.startswith("### "):
            flush_paragraph()
            blocks.append(("h3", stripped[4:].strip()))
            continue

        if stripped.startswith("#### "):
            flush_paragraph()
            blocks.append(("h4", stripped[5:].strip()))
            continue

        if re.match(r"^\d+\.\s+", stripped):
            flush_paragraph()
            blocks.append(("li", stripped))
            continue

        paragraph_buffer.append(stripped)

    flush_paragraph()
    return cover_title, cover_subtitle, blocks


def add_cover(story, title: str, subtitle: str, styles) -> None:
    story.append(Spacer(1, 45 * mm))
    story.append(Paragraph(convert_inline_markdown(title), styles["cover_title"]))
    story.append(Spacer(1, 6 * mm))
    story.append(HRFlowable(width="70%", thickness=1.2, color=colors.HexColor("#40617f")))
    story.append(Spacer(1, 8 * mm))
    story.append(Paragraph(convert_inline_markdown(subtitle), styles["cover_subtitle"]))
    story.append(Spacer(1, 108 * mm))
    story.append(
        Paragraph(
            "WeatherPlanner Competition Documentation",
            styles["meta"],
        )
    )
    story.append(PageBreak())


def build_story() -> list:
    register_fonts()
    styles = build_styles()
    lines = SOURCE.read_text(encoding="utf-8").splitlines()
    cover_title, cover_subtitle, blocks = parse_markdown(lines)

    story = []
    add_cover(story, cover_title, cover_subtitle or "技术文档", styles)

    for kind, text in blocks:
        if kind == "h1":
            story.append(Paragraph(convert_inline_markdown(text), styles["h1"]))
            story.append(HRFlowable(width="100%", thickness=0.6, color=colors.HexColor("#d6dde5")))
            story.append(Spacer(1, 3 * mm))
        elif kind == "h2":
            story.append(Paragraph(convert_inline_markdown(text), styles["h2"]))
        elif kind == "h3":
            story.append(Paragraph(convert_inline_markdown(text), styles["h3"]))
        elif kind == "h4":
            story.append(Paragraph(convert_inline_markdown(text), styles["h4"]))
        elif kind == "li":
            story.append(Paragraph(convert_inline_markdown(text), styles["list"]))
        else:
            story.append(Paragraph(convert_inline_markdown(text), styles["body"]))

    return story


def draw_page_number(canvas, doc) -> None:
    canvas.saveState()
    canvas.setFont("STSong-Light", 9)
    canvas.setFillColor(colors.HexColor("#6c7a89"))
    width, _height = A4
    canvas.drawRightString(width - 20 * mm, 12 * mm, f"{canvas.getPageNumber()}")
    canvas.restoreState()


def main() -> None:
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_OUTPUT
    doc = SimpleDocTemplate(
        str(output),
        pagesize=A4,
        leftMargin=22 * mm,
        rightMargin=22 * mm,
        topMargin=20 * mm,
        bottomMargin=18 * mm,
        title="面向专业气象服务的大模型驱动自然语言中间层与工作流执行基座",
        author="OpenAI Codex",
    )
    story = build_story()
    doc.build(story, onFirstPage=draw_page_number, onLaterPages=draw_page_number)
    print(f"PDF generated: {output}")


if __name__ == "__main__":
    main()
