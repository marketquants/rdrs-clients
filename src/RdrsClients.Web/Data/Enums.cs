namespace RdrsClients.Web.Data;

// Values recovered from the old XAF database (stored as int).

public enum PaymentType
{
    None = 0,
    BankTransfer = 1,
    Cash = 2,
    bKash = 3,
    Nagad = 4,
    Card = 5, // never used in the old data; name is a guess
    Cheque = 6,
}

public enum SettlementType
{
    Vat = 1,
    Tax = 2,
}

public enum ChallanType
{
    Mushak_6_6 = 1,
    Coupon = 2,
    TreasuryChallan = 3,
    TreasuryChallanWithAttachment = 4,
    Certificate = 5, // name is a guess: rows hold certificate numbers, mostly TAX
}

public enum EmailType
{
    Reminder = 0,
    PaymentConfirmation = 1,
}

public enum EmailStatus
{
    Sent = 0,
    Pending = 1,
    Failed = 2,
}

public enum ContactTitle
{
    Mr = 0,
    Ms = 1,
}

public static class EnumText
{
    public static string Of(PaymentType t) => t switch
    {
        PaymentType.BankTransfer => "Bank Transfer",
        PaymentType.None => "Not paid",
        _ => t.ToString(),
    };

    public static string Of(ChallanType t) => t switch
    {
        ChallanType.Mushak_6_6 => "Mushak 6.6",
        ChallanType.TreasuryChallan => "Treasury Challan",
        ChallanType.TreasuryChallanWithAttachment => "Treasury Challan with Attachment",
        _ => t.ToString(),
    };

    public static string Of(SettlementType t) => t == SettlementType.Vat ? "VAT" : "TAX";

    public static string Of(ContactTitle? t) => t == ContactTitle.Ms ? "Ms." : "Mr.";
}
