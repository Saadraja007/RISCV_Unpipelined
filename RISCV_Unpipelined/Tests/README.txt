RISC-V (risc_ip) hardware tests - XSCT
=======================================

Memory map: PM 0x40000000 (8 KB) | DM 0x42000000 (8 KB) | reset GPIO 0x41200000 (1 = reset)

Folders (each one has the same set of files):
  R_Type            add sub sll slt sltu xor srl sra or and
  I_Type            addi slti sltiu xori ori andi slli srli srai
  I_Type_Load       lb lh lw lbu lhu (+ load-use hazards)
  S_Type            sb sh sw
  B_Type            beq bne blt bge bltu bgeu (taken / not taken / loops)
  U_Type            lui auipc
  J_Type            jal jalr (forward, backward, link, call/return)
  All_Instructions  all 37 instructions in one program

Files in each folder:
  instruction.txt   program (hex + assembly comment)        -> PM
  DataMemory.txt    initial data (input data + DEADBEEF)   -> DM
  instruction.bin   binary of instruction.txt (little endian)
  DataMemory.bin    binary of DataMemory.txt
  expected.txt      expected DM words after the program ran
  load_mem.tcl      txt->bin, load PM+DM, run, compare with expected.txt
  result_log.txt    (created when you run load_mem.tcl)

How to run (XSCT console, after connect / fpga / targets like your manual test):
  source C:/Users/SAAD-1214/ocm_bramV5_notGate_100Mhz/Tests/R_Type/load_mem.tcl
  ...or every test:
  source C:/Users/SAAD-1214/ocm_bramV5_notGate_100Mhz/Tests/run_all.tcl

Result slots: every check writes one word to DM starting at 0x100 (0x42000100).
Branch/jump checks store 1 when the core behaved correctly.

To edit/add tests: change Tests/tools/rv_gen.cs, then run
  powershell -ExecutionPolicy Bypass -File Tests\tools\gen_tests.ps1
(it re-assembles everything and recomputes expected.txt with a reference model).
