// ============================================================
// SWIFT MX PDF Generator  — pacs.008.001.08 / SAA 2.0
// NuGet:  itext7  +  itext7.bouncy-castle-adapter  (same version)
//         UglyToad.PdfPig
// ============================================================

using iText.IO.Font.Constants;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Draw;
using iText.Layout;
using iText.Layout.Borders;
using iText.Layout.Element;
using iText.Layout.Properties;
using System.Text;
using System.Xml;


class Program
{
    // ── Fonts ────────────────────────────────────────────────
    static readonly PdfFont Regular = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
    static readonly PdfFont Bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
    static readonly PdfFont Italic = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_OBLIQUE);

    // ── Colors ───────────────────────────────────────────────
    static readonly Color Navy = new DeviceRgb(0x1A, 0x37, 0x5E);
    static readonly Color DBlue = new DeviceRgb(0x2C, 0x52, 0x82);
    static readonly Color LBlue = new DeviceRgb(0xEB, 0xF2, 0xFF);
    static readonly Color DGray = new DeviceRgb(0x2D, 0x37, 0x48);
    static readonly Color MGray = new DeviceRgb(0x71, 0x80, 0x96);
    static readonly Color LGray = new DeviceRgb(0xCB, 0xD5, 0xE0);
    static readonly Color Stripe = new DeviceRgb(0xF7, 0xFA, 0xFF);
    static readonly Color White = ColorConstants.WHITE;
    static readonly Color SubBlue = new DeviceRgb(0xA0, 0xC4, 0xFF);

    // ── Paragraph helpers ────────────────────────────────────
    static Paragraph Reg(string t, float sz, Color c = null!) =>
        new Paragraph(t).SetFont(Regular).SetFontSize(sz)
            .SetFontColor(c ?? DGray).SetMultipliedLeading(1.2f);

    static Paragraph Bld(string t, float sz, Color c = null!) =>
        new Paragraph(t).SetFont(Bold).SetFontSize(sz)
            .SetFontColor(c ?? DGray).SetMultipliedLeading(1.2f);

    static Paragraph Itl(string t, float sz, Color c = null!) =>
        new Paragraph(t).SetFont(Italic).SetFontSize(sz)
            .SetFontColor(c ?? DGray).SetMultipliedLeading(1.2f);

    // ============================================================
    // ENTRY POINT
    // ============================================================
    static void Main(string[] args)
    {
        Console.Write("Enter SWIFT file path (XML / TXT / PDF): ");
        string input = (Console.ReadLine() ?? "").Trim('"');

        if (!File.Exists(input)) { Console.WriteLine("File not found."); return; }

        string xml = ReadToXml(input);
        var data = ParsePacs008(xml);

        string output = System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(input) ?? ".",
            System.IO.Path.GetFileNameWithoutExtension(input) + "_SWIFT_Report.pdf");

        BuildPdf(data, output);
        Console.WriteLine("\n✔  " + output);
    }

    // ============================================================
    // 1. FILE → XML STRING
    // ============================================================
    static string ReadToXml(string path)
    {
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".xml" || ext == ".txt")
            return File.ReadAllText(path, Encoding.UTF8);

        if (ext == ".pdf")
        {
            var sb = new StringBuilder();
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(path);
            foreach (var page in pdf.GetPages()) sb.AppendLine(page.Text);
            return sb.ToString();
        }
        throw new Exception("Unsupported type: " + ext);
    }

    // ============================================================
    // 2. PARSE — targeted on pacs.008.001.08 inside SAA envelope
    // ============================================================
    record SwiftData(
        string RefId, string MsgId, string Uetr,
        string CreDate, string SttlmDate,
        string Currency, string Amount,
        string SenderName, string SenderAddr,
        string SenderIban, string SenderBic, string SenderCountry,
        string ReceiverName, string ReceiverAddr,
        string ReceiverAcct, string ReceiverBic,
        string SenderBankBic, string ReceiverBankBic,
        string Purpose, string Charges
    );

    static SwiftData ParsePacs008(string xml)
    {
        var doc = new XmlDocument();
        doc.LoadXml(xml);

        // ── Helper: find ANY element with this local name, return first ──
        XmlNode FindNode(string localName)
        {
            foreach (XmlNode n in doc.GetElementsByTagName("*"))
                if (LocalName(n) == localName) return n;
            return null!;
        }

        string Val(string localName, string attrName = null!)
        {
            var n = FindNode(localName);
            if (n == null) return "—";
            if (attrName != null)
                return n.Attributes?[attrName]?.Value?.Trim() ?? "—";
            var t = n.InnerText.Trim();
            return t.Length > 0 ? t : "—";
        }

        // ── Helper: find child of a SPECIFIC parent ───────────────────
        XmlNode FindChildOf(string parentLocal, string childLocal)
        {
            foreach (XmlNode n in doc.GetElementsByTagName("*"))
            {
                if (LocalName(n) != parentLocal) continue;
                foreach (XmlNode c in n.ChildNodes)
                    if (LocalName(c) == childLocal) return c;
            }
            return null!;
        }

        string ValChild(string parentLocal, string childLocal)
        {
            var n = FindChildOf(parentLocal, childLocal);
            var t = n?.InnerText.Trim();
            return string.IsNullOrEmpty(t) ? "—" : t;
        }

        // ── Helper: collect AdrLine inside Dbtr/Cdtr > PstlAdr ───────
        string Address(string partyTag)
        {
            foreach (XmlNode party in doc.GetElementsByTagName("*"))
            {
                if (LocalName(party) != partyTag) continue;
                foreach (XmlNode child in party.ChildNodes)
                {
                    if (LocalName(child) != "PstlAdr") continue;
                    var lines = new List<string>();
                    foreach (XmlNode adr in child.ChildNodes)
                        if (LocalName(adr) == "AdrLine" && !string.IsNullOrWhiteSpace(adr.InnerText))
                            lines.Add(adr.InnerText.Trim());
                    return lines.Count > 0 ? string.Join(", ", lines) : "—";
                }
            }
            return "—";
        }

        // ── Helper: BICFI inside a specific agent tag ─────────────────
        string AgentBic(string agentTag)
        {
            foreach (XmlNode n in doc.GetElementsByTagName("*"))
            {
                if (LocalName(n) != agentTag) continue;
                foreach (XmlNode desc in n.Flatten())
                    if (LocalName(desc) == "BICFI") return desc.InnerText.Trim();
            }
            return "—";
        }

        // ── Helper: creditor account (Othr or IBAN) ───────────────────
        string CdtrAccount()
        {
            foreach (XmlNode n in doc.GetElementsByTagName("*"))
            {
                if (LocalName(n) != "CdtrAcct") continue;
                foreach (XmlNode desc in n.Flatten())
                {
                    if (LocalName(desc) == "IBAN") return desc.InnerText.Trim();
                }
                // Othr > Id
                foreach (XmlNode desc in n.Flatten())
                {
                    if (LocalName(desc) == "Id" &&
                        LocalName(desc.ParentNode!) == "Othr")
                        return desc.InnerText.Trim();
                }
            }
            return "—";
        }

        // ── Extract ───────────────────────────────────────────────────
        string currency = Val("IntrBkSttlmAmt", "Ccy");
        string amountRaw = Val("IntrBkSttlmAmt");
        string amountFmt = double.TryParse(amountRaw, out double a)
                            ? a.ToString("N2") : amountRaw;

        string FormatDate(string raw) =>
            DateTime.TryParse(raw, out var dt) ? dt.ToString("dd MMM yyyy") : raw;

        string creRaw = Val("CreDtTm");
        string creDate = FormatDate(creRaw.Length >= 10 ? creRaw[..10] : Val("CreDt"));

        string chargeCode = Val("ChrgBr");
        string chargeLbl = chargeCode switch
        {
            "SHAR" => "SHA – Shared",
            "DEBT" => "OUR – Sender pays all",
            "CRED" => "BEN – Beneficiary pays",
            "SLEV" => "Service Level",
            _ => chargeCode
        };

        // Sender IBAN lives in DbtrAcct > Id > IBAN
        string senderIban = "—";
        foreach (XmlNode n in doc.GetElementsByTagName("*"))
        {
            if (LocalName(n) != "DbtrAcct") continue;
            foreach (XmlNode d in n.Flatten())
                if (LocalName(d) == "IBAN") { senderIban = d.InnerText.Trim(); break; }
        }

        return new SwiftData(
            RefId: Val("BizMsgIdr"),
            MsgId: Val("MsgId"),
            Uetr: Val("UETR"),
            CreDate: creDate,
            SttlmDate: FormatDate(Val("IntrBkSttlmDt")),
            Currency: currency,
            Amount: amountFmt,
            SenderName: ValChild("Dbtr", "Nm"),
            SenderAddr: Address("Dbtr"),
            SenderIban: senderIban,
            SenderBic: AgentBic("DbtrAgt"),
            SenderCountry: ValChild("Dbtr", "CtryOfRes"),
            ReceiverName: ValChild("Cdtr", "Nm"),
            ReceiverAddr: Address("Cdtr"),
            ReceiverAcct: CdtrAccount(),
            ReceiverBic: AgentBic("CdtrAgt"),
            SenderBankBic: AgentBic("InstgAgt"),
            ReceiverBankBic: AgentBic("InstdAgt"),
            Purpose: Val("Ustrd"),
            Charges: chargeLbl
        );
    }

    static string LocalName(XmlNode n) =>
        n.LocalName ?? (n.Name.Contains(':')
            ? n.Name[(n.Name.IndexOf(':') + 1)..] : n.Name);

    // ============================================================
    // 3. PDF LAYOUT
    // ============================================================
    static void BuildPdf(SwiftData d, string outputPath)
    {
        using var writer = new PdfWriter(outputPath);
        using var pdf = new iText.Kernel.Pdf.PdfDocument(writer);
        using var doc = new Document(pdf, PageSize.A4);

        // Header goes edge-to-edge; content has side margins
        doc.SetMargins(0, 0, 14, 0);

        // ── HEADER ──────────────────────────────────────────────
        var hdrTbl = new Table(UnitValue.CreatePercentArray(new float[] { 58, 42 }))
            .UseAllAvailableWidth();

        var lh = new Cell().SetBorder(Border.NO_BORDER)
            .SetBackgroundColor(Navy).SetPadding(14);
        lh.Add(Bld("SWIFT Payment Confirmation", 14, White).SetMarginBottom(3));
        lh.Add(Reg("International Wire Transfer  •  pacs.008.001.08", 8, SubBlue));
        hdrTbl.AddCell(lh);

        var rh = new Cell().SetBorder(Border.NO_BORDER)
            .SetBackgroundColor(Navy).SetPadding(14)
            .SetTextAlignment(TextAlignment.RIGHT);
        rh.Add(Bld($"Ref: {d.RefId}", 9, White).SetMarginBottom(4));
        rh.Add(Reg($"Date: {d.CreDate}", 8, SubBlue).SetMarginBottom(2));
        string uetrShort = d.Uetr.Length > 18 ? d.Uetr[..18] + "…" : d.Uetr;
        rh.Add(Reg($"UETR: {uetrShort}", 6.5f, new DeviceRgb(0x7B, 0xA7, 0xD4)));
        hdrTbl.AddCell(rh);
        doc.Add(hdrTbl);

        // ── AMOUNT STRIP ────────────────────────────────────────
        var stripTbl = new Table(UnitValue.CreatePercentArray(new float[] { 45, 55 }))
            .UseAllAvailableWidth();

        var ac = new Cell().SetBorder(Border.NO_BORDER)
            .SetBackgroundColor(DBlue).SetPadding(14)
            .SetBorderRight(new SolidBorder(new DeviceRgb(0x4A, 0x7A, 0xAD), 0.5f));
        ac.Add(Bld(d.Currency, 11, SubBlue).SetMarginBottom(2));
        ac.Add(Bld(d.Amount, 22, White).SetMarginBottom(4));
        ac.Add(Reg($"Settlement Date:  {d.SttlmDate}", 8, SubBlue));
        stripTbl.AddCell(ac);

        var mc = new Cell().SetBorder(Border.NO_BORDER)
            .SetBackgroundColor(DBlue).SetPadding(14);
        mc.Add(Bld("CHARGES", 7f, SubBlue).SetMarginBottom(2));
        mc.Add(Bld(d.Charges, 9f, White).SetMarginBottom(8));
        mc.Add(Bld("MESSAGE ID", 7f, SubBlue).SetMarginBottom(2));
        mc.Add(Reg(d.MsgId, 8.5f, White));
        stripTbl.AddCell(mc);
        doc.Add(stripTbl);

        // Switch to content margins
        doc.SetLeftMargin(22);
        doc.SetRightMargin(22);
        doc.SetTopMargin(10);

        // ── SENDER / RECEIVER ────────────────────────────────────
        SecHead(doc, "Sender & Receiver");
        TwoCol(doc, new[]
        {
            ("SENDER NAME",    d.SenderName),
            ("ADDRESS",        d.SenderAddr),
            ("IBAN",           d.SenderIban),
            ("BIC",            d.SenderBic),
            ("COUNTRY",        d.SenderCountry),
        }, new[]
        {
            ("RECEIVER NAME",  d.ReceiverName),
            ("ADDRESS",        d.ReceiverAddr),
            ("ACCOUNT NO.",    d.ReceiverAcct),
            ("BIC",            d.ReceiverBic),
            ("",               ""),
        });

        // ── BANK INFORMATION ────────────────────────────────────
        SecHead(doc, "Bank Information");
        TwoCol(doc, new[]
        {
            ("SENDER BANK BIC",   d.SenderBankBic),
            ("SENDER BANK",       BicToName(d.SenderBankBic)),
        }, new[]
        {
            ("RECEIVER BANK BIC", d.ReceiverBankBic),
            ("RECEIVER BANK",     BicToName(d.ReceiverBankBic)),
        });

        // ── TRANSFER DETAILS ────────────────────────────────────
        SecHead(doc, "Transfer Details");
        TwoCol(doc, new[]
        {
            ("CURRENCY",       d.Currency),
            ("VALUE DATE",     d.SttlmDate),
            ("CREATION DATE",  d.CreDate),
        }, new[]
        {
            ("AMOUNT",         $"{d.Currency} {d.Amount}"),
            ("CHARGES",        d.Charges),
            ("",               ""),
        });

        // ── PURPOSE ─────────────────────────────────────────────
        SecHead(doc, "Purpose of Transfer / Remittance");
        var pb = new Table(new float[] { 551 }).UseAllAvailableWidth().SetMarginTop(4);
        var pc = new Cell().SetBorder(Border.NO_BORDER)
            .SetBackgroundColor(LBlue)
            .SetBorderLeft(new SolidBorder(DBlue, 3))
            .SetPaddingTop(10).SetPaddingBottom(10)
            .SetPaddingLeft(14).SetPaddingRight(14);
        pc.Add(Reg(d.Purpose, 9, DGray));
        pb.AddCell(pc);
        doc.Add(pb);

        // ── FOOTER ──────────────────────────────────────────────
        doc.Add(new LineSeparator(new SolidLine(0.5f))
            .SetStrokeColor(LGray).SetMarginTop(10).SetMarginBottom(4));

        var ft = new Table(UnitValue.CreatePercentArray(new float[] { 60, 40 }))
            .UseAllAvailableWidth();
        var fl = new Cell().SetBorder(Border.NO_BORDER);
        fl.Add(Itl("System-generated from SWIFT MX message. " +
                   "Developed by Muhammad Sh Yaseen +963958404199, Email: casemng@gmail.com.", 6.5f, MGray));
        ft.AddCell(fl);
        var fr = new Cell().SetBorder(Border.NO_BORDER)
            .SetTextAlignment(TextAlignment.RIGHT);
        fr.Add(Reg($"pacs.008.001.08  •  {d.CreDate}", 6.5f, MGray));
        ft.AddCell(fr);
        doc.Add(ft);
    }

    // ── Section header ───────────────────────────────────────
    static void SecHead(Document doc, string title)
    {
        doc.Add(Bld(title.ToUpper(), 7f, DBlue)
            .SetMarginTop(10).SetMarginBottom(2));
        doc.Add(new LineSeparator(new SolidLine(0.8f))
            .SetStrokeColor(DBlue).SetMarginBottom(3));
    }

    // ── Two-column field table ───────────────────────────────
    static void TwoCol(Document doc,
        (string L, string V)[] left, (string L, string V)[] right)
    {
        int rows = Math.Max(left.Length, right.Length);
        var tbl = new Table(UnitValue.CreatePercentArray(new float[] { 50, 50 }))
            .UseAllAvailableWidth().SetMarginBottom(2);

        for (int i = 0; i < rows; i++)
        {
            var bg = i % 2 == 0 ? Stripe : White;
            tbl.AddCell(FCell(i < left.Length ? left[i] : ("", ""), bg, pr: 8));
            tbl.AddCell(FCell(i < right.Length ? right[i] : ("", ""), bg, pl: 8));
        }
        doc.Add(tbl);
    }

    static Cell FCell((string L, string V) p, Color bg,
                       float pl = 6, float pr = 6)
    {
        var c = new Cell().SetBorder(Border.NO_BORDER)
            .SetBackgroundColor(bg)
            .SetPaddingTop(4).SetPaddingBottom(4)
            .SetPaddingLeft(pl).SetPaddingRight(pr);
        if (!string.IsNullOrEmpty(p.L))
            c.Add(Bld(p.L, 6.5f, MGray).SetMarginBottom(1));
        if (!string.IsNullOrEmpty(p.V))
            c.Add(Reg(p.V, 8.5f, DGray));
        return c;
    }

    // ── BIC → Bank name ──────────────────────────────────────
    static string BicToName(string bic)
    {
        if (string.IsNullOrEmpty(bic) || bic == "—") return "—";
        string b = bic.ToUpperInvariant();
        if (b.StartsWith("NBAD") || b.StartsWith("FABD")) return "First Abu Dhabi Bank (FAB)";
        if (b.StartsWith("AXIS")) return "Axis Bank Ltd";
        if (b.StartsWith("HDFC")) return "HDFC Bank";
        if (b.StartsWith("ICIC")) return "ICICI Bank";
        if (b.StartsWith("IRVT")) return "BNY Mellon";
        if (b.StartsWith("CITI")) return "Citibank";
        if (b.StartsWith("DEUT")) return "Deutsche Bank";
        if (b.StartsWith("HSBC")) return "HSBC Bank";
        if (b.StartsWith("BARB")) return "Barclays Bank";
        if (b.StartsWith("CHAS")) return "JPMorgan Chase";
        if (b.StartsWith("WFBI")) return "Wells Fargo Bank";
        return bic;
    }
}

// ── Extension: flatten all descendants ───────────────────────
static class XmlNodeExt
{
    public static IEnumerable<XmlNode> Flatten(this XmlNode node)
    {
        foreach (XmlNode child in node.ChildNodes)
        {
            yield return child;
            foreach (var desc in child.Flatten())
                yield return desc;
        }
    }
}