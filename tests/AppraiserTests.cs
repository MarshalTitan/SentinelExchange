namespace SentinelExchange;

internal static class AppraiserTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool pass,string label)
        {
            if(!pass)throw new InvalidOperationException("Appraiser · "+label);
            ++checks;
        }
        const string target="Rarefied Molybdenum Pliers";
        var rows=new AppraisalRows(target);
        Check(AppraisalRows.Header(0x12) && AppraisalRows.Header(0x44) && !AppraisalRows.Header(0x11),
            "strip category and section headers but preserve group tails");
        rows.Observe(target+" Replica",true,false);
        rows.Observe("Molybdenum Pliers",false,false);
        Check(rows.Usable && rows.Index<0 && !rows.Selected,"no substring or prefix substitution");
        var otherTab=rows;
        rows.Observe(target,false,false);
        Check(rows.Index==2 && !rows.Selected,"count rows independently of the selected renderer");
        var duplicate=rows;
        duplicate.Observe(target,true,false);
        Check(!duplicate.Usable && duplicate.Index<0 && !duplicate.Selected,"reject duplicate labels");
        var disabled=new AppraisalRows(target);
        disabled.Observe(target,true,true);
        Check(!disabled.Usable && !disabled.Selected,"disabled row");
        var matching=new AppraisalRows(target);
        matching.Observe(target,true,false);
        Check(matching.Index==0 && matching.Selected,"exact enabled selection");
        var sequence=new AppraisalSelection();
        var order=Guid.NewGuid();
        Check(sequence.Advance(Guid.Empty,1000,matching)==Pick.Wait &&
            sequence.Advance(order,1000,default)==Pick.Wait,"no request on missing receipt or tree");
        Check(sequence.Advance(order,1000,otherTab)==Pick.Category,"enter the job tab");
        Check(sequence.Advance(order,1400,rows)==Pick.Wait && sequence.Advance(order,1500,otherTab)==Pick.Wait,
            "wait for category and never repeat the request");
        Check(sequence.Advance(order,1800,rows)==Pick.Item,"select the exact row");
        Check(sequence.Advance(order,1900,matching)==Pick.Wait && sequence.Advance(order,2500,rows)==Pick.Wait,
            "wait for the renderer and never repeat the item request");
        Check(sequence.Advance(order,2600,duplicate)==Pick.Wait &&
            sequence.Advance(order,2700,disabled)==Pick.Wait,"ambiguous or disabled after callback");
        Check(sequence.Advance(order,2800,matching)==Pick.Verified,"matching live row required before submit");
        Check(sequence.Advance(Guid.NewGuid(),2900,matching)==Pick.Verified,"confirmed selection survives consecutive receipts");
        Check(sequence.Advance(Guid.NewGuid(),3100,otherTab)==Pick.Category,"selection attempts scoped to a single receipt");
        Console.WriteLine($"PASS {checks} appraisal selection, ambiguity and callback pacing checks");
    }
}
