// ============================================================================
//  rv_gen.cs  -  RV32I test generator for the RISCV core (risc_ip.sv)
//
//  * mini assembler   : assembly text  -> 32-bit machine code
//  * reference model  : runs the program like a golden RV32I CPU and records
//                       the final Data Memory -> expected.txt
//  * writes per folder: instruction.txt, DataMemory.txt, instruction.bin,
//                       DataMemory.bin, expected.txt, load_mem.tcl
//
//  Run with:  powershell -ExecutionPolicy Bypass -File Tests\tools\gen_tests.ps1
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

public class RvLine
{
    public bool IsSection;
    public string Text;
    public string Note;
    public int Pc;
    public uint Word;
}

public class RvResult
{
    public int Addr;
    public string Desc;
}

// ----------------------------------------------------------------------------
//  Program builder + assembler
// ----------------------------------------------------------------------------
public class RvProg
{
    public List<RvLine> Lines = new List<RvLine>();
    public Dictionary<string, int> Labels = new Dictionary<string, int>();
    public Dictionary<int, List<string>> LabelsAt = new Dictionary<int, List<string>>();
    public List<RvResult> Results = new List<RvResult>();
    public int Pc = 0;
    public int ResPtr = RvGen.RES_BASE;

    public void Sec(string t)
    {
        RvLine l = new RvLine();
        l.IsSection = true;
        l.Text = t;
        Lines.Add(l);
    }

    public void I(string asm) { I(asm, null); }

    public void I(string asm, string note)
    {
        RvLine l = new RvLine();
        l.Text = asm;
        l.Note = note;
        l.Pc = Pc;
        Lines.Add(l);
        Pc += 4;
    }

    public void L(string name)
    {
        if (Labels.ContainsKey(name)) throw new Exception("duplicate label " + name);
        Labels[name] = Pc;
        if (!LabelsAt.ContainsKey(Pc)) LabelsAt[Pc] = new List<string>();
        LabelsAt[Pc].Add(name);
    }

    // store register 'reg' into the next result slot
    public void Res(int reg, string desc)
    {
        if (ResPtr > 2047) throw new Exception("result area overflow (sw offset > 2047)");
        I("sw x" + reg + "," + ResPtr + "(x0)", "-> result @0x" + ResPtr.ToString("X3"));
        RvResult r = new RvResult();
        r.Addr = ResPtr;
        r.Desc = desc;
        Results.Add(r);
        ResPtr += 4;
    }

    // reserve a result slot (used by store tests that write the slot themselves)
    public int Slot(string desc)
    {
        if (ResPtr > 2047) throw new Exception("result area overflow");
        RvResult r = new RvResult();
        r.Addr = ResPtr;
        r.Desc = desc;
        Results.Add(r);
        ResPtr += 4;
        return r.Addr;
    }

    // load 32-bit constant (lui + addi)
    public void Li(int reg, uint v)
    {
        int sv = (int)v;
        if (sv >= -2048 && sv <= 2047) { I("addi x" + reg + ",x0," + sv); return; }
        int hi = (int)((((long)v + 0x800) >> 12) & 0xFFFFF);
        int lo = (int)(v - (((uint)hi) << 12));
        I("lui x" + reg + ",0x" + hi.ToString("X"));
        if (lo != 0) I("addi x" + reg + ",x" + reg + "," + lo);
    }

    // load address of a label (lui + addi)
    public void La(int reg, string label)
    {
        I("lui x" + reg + ",%hi(" + label + ")");
        I("addi x" + reg + ",x" + reg + ",%lo(" + label + ")");
    }

    public void Assemble()
    {
        foreach (RvLine l in Lines)
        {
            if (l.IsSection) continue;
            try { l.Word = Encode(l.Text, l.Pc); }
            catch (Exception e)
            {
                throw new Exception("Assembling '" + l.Text + "' @0x" + l.Pc.ToString("X3") + ": " + e.Message);
            }
        }
    }

    public uint[] Words()
    {
        List<uint> w = new List<uint>();
        foreach (RvLine l in Lines) if (!l.IsSection) w.Add(l.Word);
        return w.ToArray();
    }

    // ---------------------------------------------------------------- helpers
    int Lab(string s)
    {
        s = s.Trim();
        int off = 0;
        int k = Math.Max(s.LastIndexOf('+'), s.LastIndexOf('-'));
        if (k > 0)
        {
            off = (int)RvGen.ParseNum(s.Substring(k));
            s = s.Substring(0, k).Trim();
        }
        if (!Labels.ContainsKey(s)) throw new Exception("unknown label '" + s + "'");
        return Labels[s] + off;
    }

    long Imm(string s, int pc, bool pcrel)
    {
        s = s.Trim();
        if (s.StartsWith("%hi(") && s.EndsWith(")"))
        {
            long a = Lab(s.Substring(4, s.Length - 5));
            return ((a + 0x800) >> 12) & 0xFFFFF;
        }
        if (s.StartsWith("%lo(") && s.EndsWith(")"))
        {
            long a = Lab(s.Substring(4, s.Length - 5));
            long hi = (a + 0x800) >> 12;
            return a - (hi << 12);
        }
        long v;
        if (RvGen.TryNum(s, out v)) return v;
        int t = Lab(s);
        return pcrel ? (t - pc) : t;
    }

    static int Reg(string s)
    {
        s = s.Trim().ToLower();
        if (!s.StartsWith("x")) throw new Exception("bad register '" + s + "'");
        int r = int.Parse(s.Substring(1), CultureInfo.InvariantCulture);
        if (r < 0 || r > 31) throw new Exception("bad register '" + s + "'");
        return r;
    }

    // "imm(rs1)" -> imm text, rs1
    static void Mem(string s, out string imm, out int rs1)
    {
        s = s.Trim();
        int p = s.LastIndexOf('(');
        if (p < 0 || !s.EndsWith(")")) throw new Exception("expected imm(rs1), got '" + s + "'");
        imm = s.Substring(0, p).Trim();
        if (imm == "") imm = "0";
        rs1 = Reg(s.Substring(p + 1, s.Length - p - 2));
    }

    static void Need(string[] op, int n)
    {
        if (op.Length != n) throw new Exception("expected " + n + " operands, got " + op.Length);
    }

    static uint EncR(int f7, int f3, int rd, int rs1, int rs2)
    {
        return (uint)((f7 << 25) | (rs2 << 20) | (rs1 << 15) | (f3 << 12) | (rd << 7) | 0x33);
    }

    static uint EncI(int op, int f3, int rd, int rs1, long imm)
    {
        if (imm < -2048 || imm > 2047) throw new Exception("I-imm out of range: " + imm);
        return (uint)((((int)imm & 0xFFF) << 20) | (rs1 << 15) | (f3 << 12) | (rd << 7) | op);
    }

    static uint EncS(int f3, int rs1, int rs2, long imm)
    {
        if (imm < -2048 || imm > 2047) throw new Exception("S-imm out of range: " + imm);
        int i = (int)imm;
        return (uint)((((i >> 5) & 0x7F) << 25) | (rs2 << 20) | (rs1 << 15) | (f3 << 12) | ((i & 0x1F) << 7) | 0x23);
    }

    static uint EncB(int f3, int rs1, int rs2, long imm)
    {
        if (imm < -4096 || imm > 4094 || (imm & 1) != 0) throw new Exception("B-imm invalid: " + imm);
        int i = (int)imm;
        return (uint)((((i >> 12) & 1) << 31) | (((i >> 5) & 0x3F) << 25) | (rs2 << 20) | (rs1 << 15) |
                      (f3 << 12) | (((i >> 1) & 0xF) << 8) | (((i >> 11) & 1) << 7) | 0x63);
    }

    static uint EncJ(int rd, long imm)
    {
        if (imm < -1048576 || imm > 1048574 || (imm & 1) != 0) throw new Exception("J-imm invalid: " + imm);
        int i = (int)imm;
        return (uint)((((i >> 20) & 1) << 31) | (((i >> 1) & 0x3FF) << 21) | (((i >> 11) & 1) << 20) |
                      (((i >> 12) & 0xFF) << 12) | (rd << 7) | 0x6F);
    }

    static uint EncU(int op, int rd, long imm)
    {
        if (imm < 0 || imm > 0xFFFFF) throw new Exception("U-imm out of range (0..0xFFFFF): " + imm);
        return (uint)((((uint)imm) << 12) | ((uint)rd << 7) | (uint)op);
    }

    public uint Encode(string text, int pc)
    {
        string t = text.Trim();
        int sp = t.IndexOf(' ');
        string mn = (sp < 0 ? t : t.Substring(0, sp)).ToLower();
        string rest = sp < 0 ? "" : t.Substring(sp + 1);
        string[] op = rest.Trim() == "" ? new string[0] : rest.Split(',');
        for (int i = 0; i < op.Length; i++) op[i] = op[i].Trim();

        string imm; int rs1;
        switch (mn)
        {
            // ---------------- R-type
            case "add":  Need(op, 3); return EncR(0x00, 0, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "sub":  Need(op, 3); return EncR(0x20, 0, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "sll":  Need(op, 3); return EncR(0x00, 1, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "slt":  Need(op, 3); return EncR(0x00, 2, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "sltu": Need(op, 3); return EncR(0x00, 3, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "xor":  Need(op, 3); return EncR(0x00, 4, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "srl":  Need(op, 3); return EncR(0x00, 5, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "sra":  Need(op, 3); return EncR(0x20, 5, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "or":   Need(op, 3); return EncR(0x00, 6, Reg(op[0]), Reg(op[1]), Reg(op[2]));
            case "and":  Need(op, 3); return EncR(0x00, 7, Reg(op[0]), Reg(op[1]), Reg(op[2]));

            // ---------------- I-type ALU
            case "nop":   Need(op, 0); return EncI(0x13, 0, 0, 0, 0);
            case "addi":  Need(op, 3); return EncI(0x13, 0, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, false));
            case "slti":  Need(op, 3); return EncI(0x13, 2, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, false));
            case "sltiu": Need(op, 3); return EncI(0x13, 3, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, false));
            case "xori":  Need(op, 3); return EncI(0x13, 4, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, false));
            case "ori":   Need(op, 3); return EncI(0x13, 6, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, false));
            case "andi":  Need(op, 3); return EncI(0x13, 7, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, false));
            case "slli":
            case "srli":
            case "srai":
            {
                Need(op, 3);
                long sh = Imm(op[2], pc, false);
                if (sh < 0 || sh > 31) throw new Exception("shamt out of range: " + sh);
                int f3 = mn == "slli" ? 1 : 5;
                int f7 = mn == "srai" ? 0x20 : 0;
                return (uint)((f7 << 25) | ((int)sh << 20) | (Reg(op[1]) << 15) | (f3 << 12) | (Reg(op[0]) << 7) | 0x13);
            }

            // ---------------- I-type loads
            case "lb":  Need(op, 2); Mem(op[1], out imm, out rs1); return EncI(0x03, 0, Reg(op[0]), rs1, Imm(imm, pc, false));
            case "lh":  Need(op, 2); Mem(op[1], out imm, out rs1); return EncI(0x03, 1, Reg(op[0]), rs1, Imm(imm, pc, false));
            case "lw":  Need(op, 2); Mem(op[1], out imm, out rs1); return EncI(0x03, 2, Reg(op[0]), rs1, Imm(imm, pc, false));
            case "lbu": Need(op, 2); Mem(op[1], out imm, out rs1); return EncI(0x03, 4, Reg(op[0]), rs1, Imm(imm, pc, false));
            case "lhu": Need(op, 2); Mem(op[1], out imm, out rs1); return EncI(0x03, 5, Reg(op[0]), rs1, Imm(imm, pc, false));

            // ---------------- S-type
            case "sb": Need(op, 2); Mem(op[1], out imm, out rs1); return EncS(0, rs1, Reg(op[0]), Imm(imm, pc, false));
            case "sh": Need(op, 2); Mem(op[1], out imm, out rs1); return EncS(1, rs1, Reg(op[0]), Imm(imm, pc, false));
            case "sw": Need(op, 2); Mem(op[1], out imm, out rs1); return EncS(2, rs1, Reg(op[0]), Imm(imm, pc, false));

            // ---------------- B-type
            case "beq":  Need(op, 3); return EncB(0, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, true));
            case "bne":  Need(op, 3); return EncB(1, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, true));
            case "blt":  Need(op, 3); return EncB(4, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, true));
            case "bge":  Need(op, 3); return EncB(5, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, true));
            case "bltu": Need(op, 3); return EncB(6, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, true));
            case "bgeu": Need(op, 3); return EncB(7, Reg(op[0]), Reg(op[1]), Imm(op[2], pc, true));

            // ---------------- J-type / JALR
            case "jal":  Need(op, 2); return EncJ(Reg(op[0]), Imm(op[1], pc, true));
            case "jalr": Need(op, 2); Mem(op[1], out imm, out rs1); return EncI(0x67, 0, Reg(op[0]), rs1, Imm(imm, pc, false));

            // ---------------- U-type
            case "lui":   Need(op, 2); return EncU(0x37, Reg(op[0]), Imm(op[1], pc, false));
            case "auipc": Need(op, 2); return EncU(0x17, Reg(op[0]), Imm(op[1], pc, false));
        }
        throw new Exception("unknown mnemonic '" + mn + "'");
    }
}

// ----------------------------------------------------------------------------
//  Golden reference model (standard RV32I behaviour)
// ----------------------------------------------------------------------------
public static class RvSim
{
    public static int Steps;

    public static void Run(uint[] pm, byte[] dm)
    {
        uint[] x = new uint[32];
        uint pc = 0;
        Steps = 0;
        while (true)
        {
            if (++Steps > 200000) throw new Exception("sim: step limit reached (endless loop?)");
            if ((pc & 3) != 0 || (pc >> 2) >= pm.Length) throw new Exception("sim: PC outside program: 0x" + pc.ToString("X"));
            uint ins = pm[pc >> 2];
            if (ins == 0x0000006F) break;                       // jal x0,0  = end of program

            uint opc = ins & 0x7F;
            int rd = (int)((ins >> 7) & 31);
            uint f3 = (ins >> 12) & 7;
            int rs1 = (int)((ins >> 15) & 31);
            int rs2 = (int)((ins >> 20) & 31);
            uint f7 = ins >> 25;
            uint a = x[rs1], b = x[rs2];
            int si = (int)ins;
            int immI = si >> 20;
            int immS = ((si >> 25) << 5) | (int)((ins >> 7) & 0x1F);
            int immB = ((si >> 31) << 12) | (int)(((ins >> 7) & 1) << 11) | (int)(((ins >> 25) & 0x3F) << 5) | (int)(((ins >> 8) & 0xF) << 1);
            int immJ = ((si >> 31) << 20) | (int)(((ins >> 12) & 0xFF) << 12) | (int)(((ins >> 20) & 1) << 11) | (int)(((ins >> 21) & 0x3FF) << 1);
            uint immU = ins & 0xFFFFF000;

            uint npc = pc + 4;
            uint wv = 0;
            bool wr = false;
            switch (opc)
            {
                case 0x33: wr = true; wv = Alu(f3, f7 == 0x20, a, b, true); break;
                case 0x13: wr = true; wv = Alu(f3, f7 == 0x20, a, (uint)immI, false); break;
                case 0x03: wr = true; wv = Load(dm, a + (uint)immI, f3); break;
                case 0x23: Store(dm, a + (uint)immS, f3, b); break;
                case 0x63:
                {
                    bool tk;
                    switch (f3)
                    {
                        case 0: tk = a == b; break;
                        case 1: tk = a != b; break;
                        case 4: tk = (int)a < (int)b; break;
                        case 5: tk = (int)a >= (int)b; break;
                        case 6: tk = a < b; break;
                        case 7: tk = a >= b; break;
                        default: throw new Exception("sim: bad branch funct3");
                    }
                    if (tk) npc = pc + (uint)immB;
                    break;
                }
                case 0x6F: wr = true; wv = pc + 4; npc = pc + (uint)immJ; break;
                case 0x67: wr = true; wv = pc + 4; npc = (a + (uint)immI) & ~1u; break;
                case 0x37: wr = true; wv = immU; break;
                case 0x17: wr = true; wv = pc + immU; break;
                default: throw new Exception("sim: illegal instruction 0x" + ins.ToString("X8") + " @0x" + pc.ToString("X"));
            }
            if (wr && rd != 0) x[rd] = wv;
            pc = npc;
        }
    }

    static uint Alu(uint f3, bool alt, uint a, uint b, bool isR)
    {
        int sh = (int)(b & 31);
        switch (f3)
        {
            case 0: return (isR && alt) ? a - b : a + b;
            case 1: return a << sh;
            case 2: return ((int)a < (int)b) ? 1u : 0u;
            case 3: return (a < b) ? 1u : 0u;
            case 4: return a ^ b;
            case 5: return alt ? (uint)((int)a >> sh) : (a >> sh);
            case 6: return a | b;
            default: return a & b;
        }
    }

    static void Chk(byte[] dm, uint ad, int n)
    {
        if (ad + n > dm.Length) throw new Exception("sim: DM access out of range 0x" + ad.ToString("X"));
    }

    static uint Load(byte[] dm, uint ad, uint f3)
    {
        switch (f3)
        {
            case 0: Chk(dm, ad, 1); return (uint)(int)(sbyte)dm[ad];
            case 1: Chk(dm, ad, 2); return (uint)(int)(short)(dm[ad] | (dm[ad + 1] << 8));
            case 2: Chk(dm, ad, 4); return (uint)(dm[ad] | (dm[ad + 1] << 8) | (dm[ad + 2] << 16) | (dm[ad + 3] << 24));
            case 4: Chk(dm, ad, 1); return dm[ad];
            case 5: Chk(dm, ad, 2); return (uint)(dm[ad] | (dm[ad + 1] << 8));
        }
        throw new Exception("sim: bad load funct3");
    }

    static void Store(byte[] dm, uint ad, uint f3, uint v)
    {
        int n = f3 == 0 ? 1 : f3 == 1 ? 2 : 4;
        Chk(dm, ad, n);
        for (int i = 0; i < n; i++) dm[ad + i] = (byte)(v >> (8 * i));
    }
}

// ----------------------------------------------------------------------------
//  Test programs
// ----------------------------------------------------------------------------
public static class RvGen
{
    public const int RES_BASE = 0x100;     // results start here (bytes); 0x000-0x0FF = input data
    public const int DATA_WORDS = 64;      // input data area (64 words)
    static int bn = 0;                     // unique label counter

    // input data area (DM word 0..)
    static readonly uint[] InputData = { 0x80818283, 0x12345678, 0xFFFFFFFF, 0x7FFF8001, 0x00000004 };
    static readonly string[] InputNote = {
        "load test data (bytes 83 82 81 80)",
        "load test data (bytes 78 56 34 12)",
        "load test data (all ones)",
        "load test data (bytes 01 80 FF 7F)",
        "pointer -> 0x004 (pointer-chase load test)" };

    // instr + store x10 to next slot
    static void T(RvProg p, string asm, string desc)
    {
        p.I(asm);
        p.Res(10, desc + "   [" + asm + "]");
    }

    // ------------------------------------------------------------- R-type
    public static void SecR(RvProg p)
    {
        p.Sec("R-TYPE (opcode 0110011)  --  setup registers");
        p.I("addi x1,x0,12");
        p.I("addi x2,x0,10");
        p.I("addi x3,x0,-8");
        p.I("addi x4,x0,3");
        p.I("lui x5,0x80000", "x5 = 0x80000000");
        p.I("addi x6,x0,-1", "x6 = 0xFFFFFFFF");
        p.I("addi x7,x0,35", "shift amount 35 (only low 5 bits = 3 used)");
        p.I("addi x8,x0,31");

        p.Sec("ADD");
        T(p, "add x10,x1,x2", "ADD 12+10");
        T(p, "add x10,x3,x4", "ADD -8+3");
        T(p, "add x10,x5,x5", "ADD overflow wraps to 0");
        T(p, "add x10,x6,x1", "ADD -1+12");
        p.Sec("SUB");
        T(p, "sub x10,x1,x2", "SUB 12-10");
        T(p, "sub x10,x2,x1", "SUB 10-12");
        T(p, "sub x10,x0,x5", "SUB 0-0x80000000");
        T(p, "sub x10,x4,x3", "SUB 3-(-8)");
        p.Sec("SLL");
        T(p, "sll x10,x1,x4", "SLL 12<<3");
        T(p, "sll x10,x4,x8", "SLL 3<<31");
        T(p, "sll x10,x1,x7", "SLL uses rs2[4:0] (35 -> 3)");
        p.Sec("SLT");
        T(p, "slt x10,x3,x4", "SLT -8<3 (true)");
        T(p, "slt x10,x4,x3", "SLT 3<-8 (false)");
        T(p, "slt x10,x5,x0", "SLT 0x80000000<0 signed (true)");
        T(p, "slt x10,x1,x1", "SLT equal (false)");
        p.Sec("SLTU");
        T(p, "sltu x10,x3,x4", "SLTU 0xFFFFFFF8<3 (false)");
        T(p, "sltu x10,x4,x3", "SLTU 3<0xFFFFFFF8 (true)");
        T(p, "sltu x10,x0,x1", "SLTU 0<12 (true)");
        T(p, "sltu x10,x6,x6", "SLTU equal (false)");
        p.Sec("XOR");
        T(p, "xor x10,x1,x2", "XOR 12^10");
        T(p, "xor x10,x3,x6", "XOR -8^-1");
        T(p, "xor x10,x1,x1", "XOR self = 0");
        p.Sec("SRL");
        T(p, "srl x10,x3,x4", "SRL 0xFFFFFFF8>>3 (logical)");
        T(p, "srl x10,x5,x8", "SRL 0x80000000>>31");
        T(p, "srl x10,x1,x7", "SRL uses rs2[4:0] (35 -> 3)");
        p.Sec("SRA");
        T(p, "sra x10,x3,x4", "SRA -8>>3 (arith)");
        T(p, "sra x10,x5,x8", "SRA 0x80000000>>31 (arith)");
        T(p, "sra x10,x1,x4", "SRA 12>>3 (positive)");
        p.Sec("OR");
        T(p, "or x10,x1,x2", "OR 12|10");
        T(p, "or x10,x5,x4", "OR 0x80000000|3");
        p.Sec("AND");
        T(p, "and x10,x1,x2", "AND 12&10");
        T(p, "and x10,x3,x6", "AND -8&-1");
        T(p, "and x10,x5,x4", "AND 0x80000000&3");
        p.Sec("x0 is read-only / dependent chains");
        p.I("add x0,x1,x2", "write to x0 must be ignored");
        T(p, "add x10,x0,x0", "x0 still 0 after add x0,..");
        p.I("add x11,x1,x0");
        p.I("add x11,x11,x11", "rd = rs1 = rs2");
        p.Res(11, "ADD x11,x11,x11 (12+12)");
        p.I("add x12,x1,x2");
        p.I("sub x12,x12,x4");
        T(p, "xor x10,x12,x1", "back-to-back chain ((12+10)-3)^12");
    }

    // ------------------------------------------------------------- I-type ALU
    public static void SecI(RvProg p)
    {
        p.Sec("I-TYPE ALU (opcode 0010011)  --  setup registers");
        p.I("addi x1,x0,12");
        p.I("addi x3,x0,-8");
        p.I("addi x4,x0,3");
        p.I("lui x5,0x80000", "x5 = 0x80000000");

        p.Sec("ADDI");
        T(p, "addi x10,x1,100", "ADDI 12+100");
        T(p, "addi x10,x1,-20", "ADDI 12-20");
        T(p, "addi x10,x0,2047", "ADDI max imm +2047");
        T(p, "addi x10,x0,-2048", "ADDI min imm -2048");
        T(p, "addi x10,x5,-1", "ADDI 0x80000000-1");
        p.Sec("SLTI");
        T(p, "slti x10,x3,-1", "SLTI -8<-1 (true)");
        T(p, "slti x10,x1,5", "SLTI 12<5 (false)");
        T(p, "slti x10,x3,-8", "SLTI -8<-8 (false)");
        T(p, "slti x10,x5,0", "SLTI 0x80000000<0 (true)");
        p.Sec("SLTIU");
        T(p, "sltiu x10,x4,5", "SLTIU 3<5 (true)");
        T(p, "sltiu x10,x3,5", "SLTIU 0xFFFFFFF8<5 (false)");
        T(p, "sltiu x10,x4,-1", "SLTIU 3<0xFFFFFFFF (true)");
        T(p, "sltiu x10,x0,1", "SLTIU 0<1 (seqz, true)");
        p.Sec("XORI");
        T(p, "xori x10,x1,127", "XORI 12^127");
        T(p, "xori x10,x1,-1", "XORI 12^-1 (NOT)");
        p.Sec("ORI");
        T(p, "ori x10,x1,48", "ORI 12|48");
        T(p, "ori x10,x0,-1", "ORI 0|-1");
        p.Sec("ANDI");
        T(p, "andi x10,x1,6", "ANDI 12&6");
        T(p, "andi x10,x3,-1", "ANDI -8&-1");
        T(p, "andi x10,x3,0x7FF", "ANDI -8&0x7FF");
        p.Sec("SLLI");
        T(p, "slli x10,x1,4", "SLLI 12<<4");
        T(p, "slli x10,x4,31", "SLLI 3<<31");
        T(p, "slli x10,x1,0", "SLLI by 0");
        p.Sec("SRLI");
        T(p, "srli x10,x3,4", "SRLI 0xFFFFFFF8>>4 (logical)");
        T(p, "srli x10,x5,31", "SRLI 0x80000000>>31");
        p.Sec("SRAI");
        T(p, "srai x10,x3,2", "SRAI -8>>2 (arith)");
        T(p, "srai x10,x5,31", "SRAI 0x80000000>>31 (arith)");
        T(p, "srai x10,x1,2", "SRAI 12>>2 (positive)");
        p.Sec("NOP / write to x0");
        p.I("nop", "addi x0,x0,0");
        p.I("addi x0,x0,5", "write to x0 must be ignored");
        T(p, "ori x10,x0,0", "x0 still 0 after addi x0,x0,5");
    }

    // ------------------------------------------------------------- loads
    public static void SecLoad(RvProg p)
    {
        p.Sec("I-TYPE LOADS (opcode 0000011)  --  DM[0x000..0x013] holds test data, see DataMemory.txt");
        p.I("addi x11,x0,8", "x11 = base address 8");

        p.Sec("LW");
        T(p, "lw x10,0(x0)", "LW DM[0x000]");
        T(p, "lw x10,4(x0)", "LW DM[0x004]");
        T(p, "lw x10,8(x0)", "LW DM[0x008]");
        T(p, "lw x10,12(x0)", "LW DM[0x00C]");
        T(p, "lw x10,4(x11)", "LW base+offset (8+4)");
        T(p, "lw x10,-4(x11)", "LW negative offset (8-4)");
        p.Sec("LB (sign extended)");
        T(p, "lb x10,0(x0)", "LB byte 0");
        T(p, "lb x10,1(x0)", "LB byte 1");
        T(p, "lb x10,2(x0)", "LB byte 2");
        T(p, "lb x10,3(x0)", "LB byte 3");
        T(p, "lb x10,4(x0)", "LB positive byte");
        T(p, "lb x10,13(x0)", "LB byte 13");
        T(p, "lb x10,15(x0)", "LB byte 15 (0x7F)");
        p.Sec("LBU (zero extended)");
        T(p, "lbu x10,0(x0)", "LBU byte 0");
        T(p, "lbu x10,3(x0)", "LBU byte 3");
        T(p, "lbu x10,13(x0)", "LBU byte 13");
        T(p, "lbu x10,-1(x11)", "LBU negative offset (byte 7)");
        p.Sec("LH (sign extended)");
        T(p, "lh x10,0(x0)", "LH half @0");
        T(p, "lh x10,2(x0)", "LH half @2");
        T(p, "lh x10,4(x0)", "LH half @4 (positive)");
        T(p, "lh x10,6(x0)", "LH half @6");
        T(p, "lh x10,12(x0)", "LH half @12");
        T(p, "lh x10,14(x0)", "LH half @14 (0x7FFF)");
        p.Sec("LHU (zero extended)");
        T(p, "lhu x10,0(x0)", "LHU half @0");
        T(p, "lhu x10,2(x0)", "LHU half @2");
        T(p, "lhu x10,12(x0)", "LHU half @12");
        T(p, "lhu x10,-2(x11)", "LHU negative offset (half @6)");
        p.Sec("Load hazards (load result used by the very next instruction)");
        p.I("lw x12,4(x0)");
        T(p, "addi x10,x12,1", "load-use: LW then ADDI +1");
        p.I("lw x12,0(x0)");
        p.I("lw x13,4(x0)");
        T(p, "add x10,x12,x13", "two LW back-to-back then ADD");
        p.I("lw x12,16(x0)", "x12 = pointer (4)");
        T(p, "lw x10,0(x12)", "pointer chase: LW address from previous LW");
        string lb = "ld_neg" + (++bn);
        p.I("addi x10,x0,0");
        p.I("lb x12,0(x0)", "x12 = 0xFFFFFF83 (negative)");
        p.I("bge x12,x0," + lb, "must NOT be taken");
        p.I("addi x10,x0,1");
        p.L(lb);
        p.Res(10, "load-use by branch: LB negative then BGE not taken -> 1");
        p.I("lw x0,4(x0)", "load into x0 must be ignored");
        T(p, "add x10,x0,x0", "x0 still 0 after lw x0");
    }

    // ------------------------------------------------------------- stores
    public static void SecStore(RvProg p)
    {
        p.Sec("S-TYPE STORES (opcode 0100011)  --  result slots start as 0xDEADBEEF");
        p.Li(12, 0x11223344);
        p.I("addi x13,x0,-1");
        p.I("addi x3,x0,-8");
        int a;

        p.Sec("SW");
        a = p.Slot("SW 0x11223344");                 p.I("sw x12," + a + "(x0)");
        a = p.Slot("SW 0xFFFFFFFF");                 p.I("sw x13," + a + "(x0)");
        a = p.Slot("SW x0 (zero)");                  p.I("sw x0," + a + "(x0)");
        p.Sec("SH");
        a = p.Slot("SH low half  (bytes 0-1) over DEADBEEF");  p.I("sh x12," + a + "(x0)");
        a = p.Slot("SH high half (bytes 2-3) over DEADBEEF");  p.I("sh x12," + (a + 2) + "(x0)");
        a = p.Slot("2x SH fill one word (FFF8 low, 3344 high)");
        p.I("sh x3," + a + "(x0)");
        p.I("sh x12," + (a + 2) + "(x0)");
        p.Sec("SB");
        a = p.Slot("SB byte 0 over DEADBEEF");       p.I("sb x12," + a + "(x0)");
        a = p.Slot("SB byte 1 over DEADBEEF");       p.I("sb x12," + (a + 1) + "(x0)");
        a = p.Slot("SB byte 2 over DEADBEEF");       p.I("sb x12," + (a + 2) + "(x0)");
        a = p.Slot("SB byte 3 over DEADBEEF");       p.I("sb x12," + (a + 3) + "(x0)");
        a = p.Slot("4x SB build 0x44434241");
        p.I("addi x14,x0,0x41"); p.I("sb x14," + a + "(x0)");
        p.I("addi x14,x0,0x42"); p.I("sb x14," + (a + 1) + "(x0)");
        p.I("addi x14,x0,0x43"); p.I("sb x14," + (a + 2) + "(x0)");
        p.I("addi x14,x0,0x44"); p.I("sb x14," + (a + 3) + "(x0)");
        p.Sec("Stores through a base register");
        a = p.Slot("SW base reg, negative offset");
        int b2 = p.Slot("SH base reg, offset 0");
        p.Li(20, (uint)b2);
        p.I("sw x12,-4(x20)");
        p.I("sh x13,0(x20)");
        a = p.Slot("SB base reg, offset +3");
        p.Li(21, (uint)a);
        p.I("sb x12,3(x21)");
        p.Sec("Store then load back");
        a = p.Slot("SW (read back below)");
        p.I("sw x12," + a + "(x0)");
        p.I("lw x10," + a + "(x0)");
        p.I("addi x10,x10,1");
        p.Res(10, "LW after SW, +1");
        a = p.Slot("SB 0x44 at byte 1 (read back below)");
        p.I("sb x12," + (a + 1) + "(x0)");
        p.I("lbu x10," + (a + 1) + "(x0)");
        p.Res(10, "LBU after SB");
        a = p.Slot("SH 0xFFF8 (read back below)");
        p.I("sh x3," + a + "(x0)");
        p.I("lh x10," + a + "(x0)");
        p.Res(10, "LH after SH (sign extended)");
    }

    // ------------------------------------------------------------- branches
    static void Br(RvProg p, string cond, bool taken, string desc)
    {
        string lb = "bskip" + (++bn);
        if (taken)
        {
            p.I("addi x10,x0,1");
            p.I(cond + "," + lb, "must be TAKEN");
            p.I("addi x10,x0,0", "must be SKIPPED");
        }
        else
        {
            p.I("addi x10,x0,0");
            p.I(cond + "," + lb, "must NOT be taken");
            p.I("addi x10,x0,1", "must EXECUTE");
        }
        p.L(lb);
        p.Res(10, desc + " -> 1 means PASS   [" + cond + "]");
    }

    public static void SecB(RvProg p)
    {
        p.Sec("B-TYPE BRANCHES (opcode 1100011)  --  every result must be 1  --  setup");
        p.I("addi x1,x0,12");
        p.I("addi x2,x0,10");
        p.I("addi x3,x0,-8");
        p.I("addi x4,x0,3");

        p.Sec("BEQ");
        Br(p, "beq x1,x1", true, "BEQ equal, taken");
        Br(p, "beq x1,x2", false, "BEQ not equal, not taken");
        Br(p, "beq x0,x0", true, "BEQ x0==x0, taken");
        p.Sec("BNE");
        Br(p, "bne x1,x2", true, "BNE not equal, taken");
        Br(p, "bne x1,x1", false, "BNE equal, not taken");
        p.Sec("BLT (signed)");
        Br(p, "blt x3,x4", true, "BLT -8<3, taken");
        Br(p, "blt x4,x3", false, "BLT 3<-8, not taken");
        Br(p, "blt x1,x1", false, "BLT equal, not taken");
        p.Sec("BGE (signed)");
        Br(p, "bge x4,x3", true, "BGE 3>=-8, taken");
        Br(p, "bge x1,x1", true, "BGE equal, taken");
        Br(p, "bge x3,x4", false, "BGE -8>=3, not taken");
        p.Sec("BLTU (unsigned)");
        Br(p, "bltu x4,x3", true, "BLTU 3<0xFFFFFFF8, taken");
        Br(p, "bltu x3,x4", false, "BLTU 0xFFFFFFF8<3, not taken");
        Br(p, "bltu x1,x1", false, "BLTU equal, not taken");
        p.Sec("BGEU (unsigned)");
        Br(p, "bgeu x3,x4", true, "BGEU 0xFFFFFFF8>=3, taken");
        Br(p, "bgeu x1,x1", true, "BGEU equal, taken");
        Br(p, "bgeu x4,x3", false, "BGEU 3>=0xFFFFFFF8, not taken");

        p.Sec("Backward branch loop: count to 5 with BNE");
        p.I("addi x13,x0,0");
        p.I("addi x14,x0,5");
        p.L("b_loop1");
        p.I("addi x13,x13,1");
        p.I("bne x13,x14,b_loop1", "backward branch");
        p.Res(13, "BNE loop counter (5 iterations)");
        p.Sec("Backward branch loop: sum 3 times with BLT");
        p.I("addi x15,x0,0");
        p.I("addi x16,x0,0");
        p.L("b_loop2");
        p.I("addi x16,x16,3");
        p.I("addi x15,x15,1");
        p.I("blt x15,x4,b_loop2", "backward branch");
        p.Res(16, "BLT loop sum 3+3+3");
        p.Sec("Long forward branch (skips 40 instructions)");
        p.I("addi x10,x0,1");
        p.I("beq x0,x0,b_far", "must be TAKEN");
        for (int i = 0; i < 40; i++) p.I("addi x10,x0,0", "must be SKIPPED");
        p.L("b_far");
        p.Res(10, "BEQ long forward jump -> 1 means PASS");
    }

    // ------------------------------------------------------------- jumps
    public static void SecJ(RvProg p)
    {
        p.Sec("J-TYPE JAL (opcode 1101111) + JALR (opcode 1100111, I-format)");

        p.Sec("JAL forward + link register");
        p.I("addi x7,x0,1");
        p.I("jal x6,j_f1");
        p.I("addi x7,x0,0", "must be SKIPPED");
        p.L("j_f1");
        p.Res(7, "JAL forward taken -> 1 means PASS");
        p.Res(6, "JAL link register = PC(jal)+4");

        p.Sec("JAL backward");
        p.I("jal x0,j_bstart", "JAL with rd=x0 (plain jump)");
        p.L("j_btarget");
        p.I("addi x8,x0,0x55");
        p.I("jal x0,j_bdone");
        p.L("j_bstart");
        p.I("addi x8,x0,0");
        p.I("jal x5,j_btarget", "backward jump");
        p.L("j_bdone");
        p.Res(8, "JAL backward reached target -> 0x55");
        p.Res(5, "JAL backward link = PC(jal)+4");
        p.Res(0, "x0 still 0 after JAL x0");

        p.Sec("JALR offset 0");
        p.I("addi x7,x0,1");
        p.La(8, "j_r1");
        p.I("jalr x6,0(x8)");
        p.I("addi x7,x0,0", "must be SKIPPED");
        p.L("j_r1");
        p.Res(7, "JALR 0(rs1) taken -> 1 means PASS");
        p.Res(6, "JALR link register = PC(jalr)+4");

        p.Sec("JALR positive offset");
        p.I("addi x7,x0,1");
        p.La(8, "j_r2-4");
        p.I("jalr x6,4(x8)");
        p.I("addi x7,x0,0", "must be SKIPPED");
        p.L("j_r2");
        p.Res(7, "JALR +4(rs1) -> 1 means PASS");

        p.Sec("JALR negative offset");
        p.I("addi x7,x0,1");
        p.La(8, "j_r3+8");
        p.I("jalr x6,-8(x8)");
        p.I("addi x7,x0,0", "must be SKIPPED");
        p.L("j_r3");
        p.Res(7, "JALR -8(rs1) -> 1 means PASS");

        p.Sec("JALR clears bit 0 of target");
        p.I("addi x7,x0,1");
        p.La(8, "j_r4+1");
        p.I("jalr x6,0(x8)", "target is odd -> bit 0 must be cleared");
        p.I("addi x7,x0,0", "must be SKIPPED");
        p.L("j_r4");
        p.Res(7, "JALR odd target, LSB cleared -> 1 means PASS");

        p.Sec("JALR with rd = rs1");
        p.La(8, "j_r5");
        p.I("jalr x8,0(x8)", "jump uses OLD x8, then x8 = link");
        p.L("j_r5");
        p.Res(8, "JALR rd=rs1 link = PC(jalr)+4");

        p.Sec("Function call / return (jal ra,func ... jalr x0,0(ra))");
        p.I("jal x0,j_calls", "jump over the function body");
        p.L("j_func");
        p.I("addi x20,x20,1", "function body: x20++");
        p.I("jalr x0,0(x1)", "return");
        p.L("j_calls");
        p.I("addi x20,x0,0");
        p.I("jal x1,j_func", "call #1");
        p.I("jal x1,j_func", "call #2");
        p.Res(20, "function called twice -> 2");
        p.Res(1, "return address of call #2");
    }

    // ------------------------------------------------------------- U-type
    public static void SecU(RvProg p)
    {
        p.Sec("U-TYPE LUI (opcode 0110111) / AUIPC (opcode 0010111)");
        p.Sec("LUI");
        T(p, "lui x10,0x12345", "LUI 0x12345");
        T(p, "lui x10,0x80000", "LUI 0x80000");
        T(p, "lui x10,0xFFFFF", "LUI 0xFFFFF");
        p.I("addi x10,x0,-1");
        T(p, "lui x10,0x1", "LUI clears low 12 bits (x10 was -1)");
        p.I("addi x10,x0,-1");
        T(p, "lui x10,0x0", "LUI 0 (x10 was -1)");
        p.Sec("LUI + ADDI (load 32-bit constant)");
        p.Li(10, 0xDEADBEEF);
        p.Res(10, "LUI+ADDI = 0xDEADBEEF");
        p.Li(10, 0x12345FFF);
        p.Res(10, "LUI+ADDI with negative low part = 0x12345FFF");
        p.Sec("AUIPC (result = PC of the auipc + imm<<12)");
        T(p, "auipc x10,0x0", "AUIPC 0 -> its own PC");
        T(p, "auipc x10,0x1", "AUIPC 1 -> PC+0x1000");
        T(p, "auipc x10,0xFFFFF", "AUIPC 0xFFFFF -> PC-0x1000");
        T(p, "auipc x10,0x80000", "AUIPC 0x80000 -> PC+0x80000000");
    }

    // ------------------------------------------------------------- utils
    public static bool TryNum(string s, out long v)
    {
        v = 0;
        s = s.Trim();
        if (s.Length == 0) return false;
        bool neg = false;
        if (s[0] == '-' || s[0] == '+') { neg = s[0] == '-'; s = s.Substring(1); }
        bool ok;
        if (s.StartsWith("0x") || s.StartsWith("0X"))
            ok = long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
        else
            ok = long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v);
        if (neg) v = -v;
        return ok;
    }

    public static long ParseNum(string s)
    {
        long v;
        if (!TryNum(s, out v)) throw new Exception("bad number '" + s + "'");
        return v;
    }

    static void SelfTest()
    {
        // known-good encodings (from the program that already passed on the board)
        string[,] k = {
            { "addi x1,x0,12", "00C00093" }, { "sw x10,32(x0)", "02A02023" },
            { "sub x10,x1,x2", "40208533" }, { "sra x10,x3,x4", "4041D533" },
            { "srai x10,x3,4", "4041D513" }, { "lui x10,0x12345", "12345537" },
            { "auipc x10,0x1", "00001517" }, { "lb x10,-1(x11)", "FFF58503" },
            { "sb x12,221(x0)", "0CC00EA3" }, { "sh x3,238(x0)", "0E301723" },
            { "beq x1,x1,8", "00108463" },    { "bne x13,x14,-4", "FEE69EE3" },
            { "jal x6,8", "0080036F" },       { "jalr x6,4(x8)", "00440367" },
            { "sltiu x10,x4,-1", "FFF23513" }, { "lhu x10,2(x0)", "00205503" },
            { "jal x0,0", "0000006F" },        { "sltu x10,x4,x3", "00323533" } };
        RvProg t = new RvProg();
        for (int i = 0; i < k.GetLength(0); i++)
        {
            string got = t.Encode(k[i, 0], 0).ToString("X8");
            if (got != k[i, 1]) throw new Exception("SELF-TEST FAILED: " + k[i, 0] + " -> " + got + " expected " + k[i, 1]);
        }
    }

    static void WriteTxt(string path, StringBuilder sb)
    {
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));   // no BOM (Tcl parser)
    }

    static void WriteBin(string path, uint[] words)
    {
        using (FileStream f = new FileStream(path, FileMode.Create))
        {
            foreach (uint w in words)
            {
                f.WriteByte((byte)w); f.WriteByte((byte)(w >> 8)); f.WriteByte((byte)(w >> 16)); f.WriteByte((byte)(w >> 24));
            }
        }
    }

    static string Build(string root, string folder, string title, string tclTemplate, params Action<RvProg>[] secs)
    {
        RvProg p = new RvProg();
        foreach (Action<RvProg> s in secs) s(p);
        p.Sec("END OF PROGRAM");
        p.L("halt");
        p.I("jal x0,halt", "endless loop = program finished");
        p.Assemble();
        uint[] pm = p.Words();
        if (pm.Length > 2048) throw new Exception(folder + ": program larger than PM (2048 words)");

        int needWords = p.ResPtr / 4;
        int dmWords = Math.Max(128, ((needWords + 15) / 16) * 16 + 16);
        uint[] dmInit = new uint[dmWords];
        for (int i = 0; i < dmWords; i++)
            dmInit[i] = i < InputData.Length ? InputData[i] : (i < DATA_WORDS ? 0u : 0xDEADBEEFu);

        byte[] dm = new byte[8192];
        for (int i = 0; i < dmWords; i++)
            for (int b = 0; b < 4; b++) dm[i * 4 + b] = (byte)(dmInit[i] >> (8 * b));
        RvSim.Run(pm, dm);

        string dir = Path.Combine(root, folder);
        Directory.CreateDirectory(dir);

        // instruction.txt
        StringBuilder si = new StringBuilder();
        si.AppendLine("// " + title);
        si.AppendLine("// Program Memory (PM) @ 0x40000000.  Format: <hex word> // <byte addr>: <assembly>");
        foreach (RvLine l in p.Lines)
        {
            if (l.IsSection) { si.AppendLine("// ---- " + l.Text + " ----"); continue; }
            string lab = "";
            if (p.LabelsAt.ContainsKey(l.Pc)) lab = string.Join(": ", p.LabelsAt[l.Pc].ToArray()) + ": ";
            string line = l.Word.ToString("X8") + " // " + l.Pc.ToString("X3") + ": " + lab + l.Text;
            if (l.Note != null) line = line.PadRight(60) + " ; " + l.Note;
            si.AppendLine(line);
        }
        WriteTxt(Path.Combine(dir, "instruction.txt"), si);

        // DataMemory.txt
        StringBuilder sd = new StringBuilder();
        sd.AppendLine("// " + title + " - initial Data Memory (DM) @ 0x42000000");
        sd.AppendLine("// 0x000-0x0FF input data, 0x" + RES_BASE.ToString("X3") + "+ result area pre-filled with DEADBEEF");
        for (int i = 0; i < dmWords; i++)
        {
            string note = i < InputNote.Length ? InputNote[i] : (i * 4 == RES_BASE ? "result area starts here" : "");
            sd.AppendLine(dmInit[i].ToString("X8") + " // 0x" + (i * 4).ToString("X3") + (note != "" ? "  " + note : ""));
        }
        WriteTxt(Path.Combine(dir, "DataMemory.txt"), sd);

        // expected.txt
        StringBuilder se = new StringBuilder();
        se.AppendLine("// " + title + " - expected DM contents after the program finished");
        se.AppendLine("// Format: <DM byte offset> <expected hex word> // description");
        foreach (RvResult r in p.Results)
        {
            uint v = (uint)(dm[r.Addr] | (dm[r.Addr + 1] << 8) | (dm[r.Addr + 2] << 16) | (dm[r.Addr + 3] << 24));
            se.AppendLine("0x" + r.Addr.ToString("X3") + " " + v.ToString("X8") + " // " + r.Desc);
        }
        WriteTxt(Path.Combine(dir, "expected.txt"), se);

        WriteBin(Path.Combine(dir, "instruction.bin"), pm);
        WriteBin(Path.Combine(dir, "DataMemory.bin"), dmInit);
        File.WriteAllText(Path.Combine(dir, "load_mem.tcl"), tclTemplate, new UTF8Encoding(false));

        return string.Format("{0,-18} {1,4} instructions, {2,4} DM words, {3,4} checks, {4,6} sim steps",
                             folder, pm.Length, dmWords, p.Results.Count, RvSim.Steps);
    }

    public static string Generate(string root, string tclTemplatePath)
    {
        SelfTest();
        string tcl = File.ReadAllText(tclTemplatePath);
        StringBuilder log = new StringBuilder();
        log.AppendLine("Encoder self-test: PASS");
        log.AppendLine(Build(root, "R_Type", "R-type test: add sub sll slt sltu xor srl sra or and", tcl, SecR));
        log.AppendLine(Build(root, "I_Type", "I-type ALU test: addi slti sltiu xori ori andi slli srli srai", tcl, SecI));
        log.AppendLine(Build(root, "I_Type_Load", "I-type load test: lb lh lw lbu lhu", tcl, SecLoad));
        log.AppendLine(Build(root, "S_Type", "S-type test: sb sh sw", tcl, SecStore));
        log.AppendLine(Build(root, "B_Type", "B-type test: beq bne blt bge bltu bgeu", tcl, SecB));
        log.AppendLine(Build(root, "U_Type", "U-type test: lui auipc", tcl, SecU));
        log.AppendLine(Build(root, "J_Type", "J-type test: jal (+ jalr)", tcl, SecJ));
        log.AppendLine(Build(root, "All_Instructions", "ALL RV32I instructions (37) in one program", tcl,
                             SecR, SecI, SecLoad, SecStore, SecB, SecJ, SecU));
        return log.ToString();
    }
}
