# =============================================================================
#  load_mem.tcl  -  XSCT script: txt -> bin -> load PM/DM -> run RISC-V -> check
#
#  Usage in the XSCT console (after connect + targets, as in your manual test):
#      source C:/Users/SAAD-1214/ocm_bramV5_notGate_100Mhz/Tests/R_Type/load_mem.tcl
#
#  Files used (same folder as this script):
#      instruction.txt  -> instruction.bin -> Program Memory @ 0x40000000
#      DataMemory.txt   -> DataMemory.bin  -> Data Memory    @ 0x42000000
#      expected.txt     -> compared with DM after the program ran
#  A report is written to result_log.txt in the same folder.
# =============================================================================

set ::RV_PM_BASE  0x40000000
set ::RV_DM_BASE  0x42000000
set ::RV_RST_GPIO 0x41200000   ;# 1 = RISC-V held in reset, 0 = running

# -----------------------------------------------------------------------------
# Strip comments ("//" and "#") and return the first token of each line.
# -----------------------------------------------------------------------------
proc rv_clean_line {line} {
    set i [string first "//" $line]
    if {$i >= 0} { set line [string range $line 0 [expr {$i - 1}]] }
    set i [string first "#" $line]
    if {$i >= 0} { set line [string range $line 0 [expr {$i - 1}]] }
    return [string trim $line]
}

proc rv_hex {tok} {
    regsub -nocase {^0x} $tok "" tok
    if {![regexp {^[0-9A-Fa-f]{1,8}$} $tok]} { error "bad hex value '$tok'" }
    scan $tok %x v
    return [expr {$v & 0xFFFFFFFF}]
}

# -----------------------------------------------------------------------------
# txt (one hex word per line) -> little-endian binary file. Returns word count.
# -----------------------------------------------------------------------------
proc rv_txt2bin {txt bin} {
    set fin [open $txt r]
    set words {}
    set ln 0
    while {[gets $fin line] >= 0} {
        incr ln
        set line [rv_clean_line $line]
        if {$line eq ""} continue
        set tok [lindex [regexp -all -inline {\S+} $line] 0]
        if {[catch {rv_hex $tok} v]} { close $fin; error "$txt line $ln: $v" }
        lappend words $v
    }
    close $fin
    set fout [open $bin w]
    fconfigure $fout -translation binary
    foreach w $words { puts -nonewline $fout [binary format i $w] }
    close $fout
    return [llength $words]
}

# -----------------------------------------------------------------------------
# Write a .bin file to memory (fast mwr -bin; word-by-word fallback)
# -----------------------------------------------------------------------------
proc rv_load_bin {bin base nwords} {
    if {[catch {mwr -bin -file $bin $base $nwords} err]} {
        puts "    (mwr -bin failed: $err) -> writing word by word"
        set f [open $bin r]
        fconfigure $f -translation binary
        set data [read $f]
        close $f
        binary scan $data iu* vals
        set a $base
        foreach v $vals {
            mwr [format 0x%08X $a] [format 0x%08X $v]
            set a [expr {$a + 4}]
        }
    }
}

# read back memory and compare with the bin contents
proc rv_verify {bin base nwords name} {
    set f [open $bin r]
    fconfigure $f -translation binary
    set data [read $f]
    close $f
    binary scan $data iu* ref
    set got [mrd -value $base $nwords]
    set bad 0
    for {set i 0} {$i < $nwords} {incr i} {
        set g [expr {[lindex $got $i] & 0xFFFFFFFF}]
        set r [expr {[lindex $ref $i] & 0xFFFFFFFF}]
        if {$g != $r} {
            if {$bad < 5} { puts [format "    %s verify mismatch @0x%08X: wrote %08X read %08X" $name [expr {$base + 4*$i}] $r $g] }
            incr bad
        }
    }
    if {$bad == 0} { puts "    $name verify OK ($nwords words)" } else { puts "    $name verify FAILED ($bad words)" }
    return $bad
}

# -----------------------------------------------------------------------------
# Main
# -----------------------------------------------------------------------------
proc rv_run_test {dir} {
    set name [file tail $dir]
    puts "=================================================================="
    puts " RISC-V test : $name"
    puts "=================================================================="

    # 1) txt -> bin
    set npm [rv_txt2bin [file join $dir instruction.txt] [file join $dir instruction.bin]]
    set ndm [rv_txt2bin [file join $dir DataMemory.txt]  [file join $dir DataMemory.bin]]
    puts " [1] txt -> bin : instruction.bin = $npm words, DataMemory.bin = $ndm words"

    # 2) hold CPU in reset and load memories
    mwr $::RV_RST_GPIO 1
    rv_load_bin [file join $dir instruction.bin] $::RV_PM_BASE $npm
    rv_load_bin [file join $dir DataMemory.bin]  $::RV_DM_BASE $ndm
    puts " [2] loaded PM @[format 0x%08X $::RV_PM_BASE], DM @[format 0x%08X $::RV_DM_BASE]"
    set vbad [rv_verify [file join $dir instruction.bin] $::RV_PM_BASE $npm "PM"]
    incr vbad [rv_verify [file join $dir DataMemory.bin] $::RV_DM_BASE $ndm "DM"]

    # 3) run: release reset, wait, hold reset again
    mwr $::RV_RST_GPIO 0
    after 50
    mwr $::RV_RST_GPIO 1
    puts " [3] CPU ran (reset released for 50 ms)"

    # 4) compare DM with expected.txt
    set fin [open [file join $dir expected.txt] r]
    set checks {}
    while {[gets $fin line] >= 0} {
        set desc ""
        set i [string first "//" $line]
        if {$i >= 0} { set desc [string trim [string range $line [expr {$i + 2}] end]] }
        set line [rv_clean_line $line]
        if {$line eq ""} continue
        set t [regexp -all -inline {\S+} $line]
        lappend checks [list [rv_hex [lindex $t 0]] [rv_hex [lindex $t 1]] $desc]
    }
    close $fin

    set maxoff 0
    foreach c $checks { if {[lindex $c 0] > $maxoff} { set maxoff [lindex $c 0] } }
    set dmvals [mrd -value $::RV_DM_BASE [expr {$maxoff / 4 + 1}]]

    set pass 0
    set fail 0
    set report {}
    lappend report [format "%-7s %-10s %-10s %-5s %s" "DMaddr" "expected" "got" "" "check"]
    foreach c $checks {
        lassign $c off exp desc
        set got [expr {[lindex $dmvals [expr {$off / 4}]] & 0xFFFFFFFF}]
        if {$got == $exp} { set st "PASS"; incr pass } else { set st "FAIL"; incr fail }
        lappend report [format "0x%03X   %08X   %08X   %-5s %s" $off $exp $got $st $desc]
    }
    lappend report ""
    lappend report "$name : $pass PASS, $fail FAIL (of [llength $checks])"
    if {$vbad != 0} { lappend report "WARNING: memory read-back verify had $vbad mismatches" }

    puts " [4] results:"
    foreach r $report { puts "    $r" }

    set fo [open [file join $dir result_log.txt] w]
    puts $fo "RISC-V test $name   [clock format [clock seconds]]"
    foreach r $report { puts $fo $r }
    close $fo

    set ::rv_last_pass $pass
    set ::rv_last_fail $fail
    return [list $pass $fail]
}

rv_run_test [file dirname [file normalize [info script]]]
