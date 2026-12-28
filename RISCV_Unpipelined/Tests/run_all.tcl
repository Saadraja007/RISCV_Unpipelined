# Runs every test folder one after another and prints a summary.
# XSCT:  source C:/Users/SAAD-1214/ocm_bramV5_notGate_100Mhz/Tests/run_all.tcl
set rv_root [file dirname [file normalize [info script]]]
set rv_summary {}
foreach t {R_Type I_Type I_Type_Load S_Type B_Type U_Type J_Type All_Instructions} {
    source [file join $rv_root $t load_mem.tcl]
    lappend rv_summary [format "  %-18s %3d PASS  %3d FAIL" $t $::rv_last_pass $::rv_last_fail]
}
puts "=================== SUMMARY ==================="
foreach s $rv_summary { puts $s }
