namespace SmartProxy;

// O scriere (PUT/POST) care trebuie aplicata pe TOATE instantele DW. Daca o instanta e indisponibila,
// scrierea ramane in coada ei din Redis si se retrimite (cu aceeasi ora) cand instanta revine.
public record PendingWrite(
    string Method,
    string PathAndQuery,
    string? Body,
    string ContentType,
    string Accept,
    DateTime TimestampUtc);

// Rezultatul unei cereri trimise unei instante DW
public record ForwardResult(
    int Status,
    string? ContentType,
    byte[] Body,
    string Node,
    string? Location,
    string? LastModified);

// Applied = 2xx (scrierea s-a aplicat); Rejected = 4xx (cererea e gresita, nu o retrimitem);
// Failed = instanta indisponibila sau 5xx (scrierea se pune in coada)
public enum Outcome { Applied, Rejected, Failed }

public record Attempt(DwInstance Instance, Outcome Outcome, ForwardResult? Result);
