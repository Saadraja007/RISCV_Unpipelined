`timescale 1ns / 1ps
//////////////////////////////////////////////////////////////////////////////////
// Company: 
// Engineer: 
// 
// Create Date: 09/01/2026 05:53:34 PM
// Design Name: 
// Module Name: RISCV
// Project Name: 
// Target Devices: 
// Target Devices: 
// Tool Versions: 
// Description: 
// 
// Dependencies: 
// 
// Revision:
// Revision 0.01 - File Created
// Additional Comments:
// 
//////////////////////////////////////////////////////////////////////////////////


module RISCV(
	input 	logic clk,
    input 	logic reset,
	output	logic [32-1:0] 		PM_PC,
	input 	logic [32-1:0]  	Instr,          // Instruction from Program Memory. 
	input 	logic 				WrEn_PM,
	output	logic 				Regfilewrite,
	output	logic [9-1:0]		addr1,					
	output	logic [9-1:0]       addr2,
	output	logic [9-1:0]      	wr_addr,
	output	logic [32-1:0] 		RISCV_out,
	input 	logic [32-1:0] 		Data1,          // Rs1 from Reg file.
	input 	logic [32-1:0] 		Data2,          // Rs2 from Reg file.
	output	logic [3:0] 		bram_Write,
	output	logic [32-1:0] 		addr_bram2,
	output	logic [32-1:0] 		str_bram,
	input 	logic [32-1:0]		RdData
	
	
	
    );
parameter RAM_WIDTH 		= 32;
//parameter RAM_ADDR_BITS 	= 9;
parameter opcode			= 7;
parameter addr_bits			= 6;
logic [RAM_WIDTH-1:0] 	PC;         	// Program counter
logic [RAM_WIDTH-1:0] 	Jalr_mux;		// jall/jalr selection Mux.
logic [RAM_WIDTH-1:0] 	Branch_Mux;		// Branch selection Mux.
         

logic [RAM_WIDTH-1:0] 		DM_out;			// Oputput of Data Memeory.
logic [RAM_WIDTH-1:0] 		Imm_ext;		// Immediate/Data1 Mux.
logic [RAM_WIDTH-1:0] 		ALU_out;		// ALU result MUX output.
		
logic [RAM_WIDTH-1:0] 		Imm;
logic [RAM_WIDTH-1:0] 		B_Imm;
logic [RAM_WIDTH-1:0] 		DM_ext;			// Mux output for (lw,lb,lh,lbu,lhu).
logic [RAM_WIDTH-1:0] 		SI_ext;			// Mux output for (sw,sh,sb).
logic [RAM_WIDTH-1:0] 		Addr_DM;
logic [RAM_WIDTH-1:0] 		ld_sh;
logic [RAM_WIDTH-1:0] 		lb;
logic [RAM_WIDTH-1:0] 		lh;
logic [RAM_WIDTH-1:0] 		lw;
logic [RAM_WIDTH-1:0] 		lbu;
logic [RAM_WIDTH-1:0] 		lhu;
logic [RAM_WIDTH-1:0] 		sb;
logic [RAM_WIDTH-1:0] 		sh;
logic [RAM_WIDTH-1:0] 		sw;
logic [RAM_WIDTH-1:0]		lui_imm;

logic [opcode-1:0] 			OpCode;
logic [opcode-1:0] 			alu 	= 7'b0110011;
logic [opcode-1:0] 			alui 	= 7'b0010011;
logic [opcode-1:0] 			loadw 	= 7'b0000011;
logic [opcode-1:0] 			storew 	= 7'b0100011;
logic [opcode-1:0] 			branchT = 7'b1100011;
logic [opcode-1:0] 			jal 	= 7'b1101111;
logic [opcode-1:0] 			jalr 	= 7'b1100111;
logic [opcode-1:0] 			auipc 	= 7'b0010111;
logic [opcode-1:0] 			lui 	= 7'b0110111;
logic [2:0] 				func3;

// -----------------------------------------------------------------------------------
//      ALU Signal
// -----------------------------------------------------------------------------------
logic [RAM_WIDTH-1 :0] 		add;
logic [RAM_WIDTH-1 :0] 		sub;
logic [RAM_WIDTH-1 :0] 		xorr;
logic [RAM_WIDTH-1 :0] 		orr;
logic [RAM_WIDTH-1 :0] 		andd;
logic [RAM_WIDTH-1 :0] 		SLL;
logic [RAM_WIDTH-1 :0] 		SRL;
logic [RAM_WIDTH-1 :0] 		SRA;
logic [RAM_WIDTH-1 :0] 		SLT;
logic [RAM_WIDTH-1 :0] 		SLTU;
logic [RAM_WIDTH-1 :0] 		Alu_out;
// -----------------------------------------------------------------------------------
//      Control Signal
// -----------------------------------------------------------------------------------

logic 		Srcsel 		;
logic [3:0]	mWritre 	;
logic		Regwrite 	;
logic [1:0] RegWB 		;
logic 		Auipcsel 	;
logic 		BranchSel	;
logic 		JalrSel		;
logic 		stall       ;     // 1 = first cycle of a load
logic 		ld_wait     ;    // 1 = second cycle of a load
assign bram_Write 	= reset ? 4'd0 : mWritre;
//assign Regfilewrite = reset ? 1'b0 : Regwrite;
assign Regfilewrite = reset ? 1'b0 : (Regwrite && !stall);

// -----------------------------------------------------------------------------------
//      Assigned value
// -----------------------------------------------------------------------------------
assign	OpCode 	= Instr[6:0];
assign	func3 	= Instr[14:12];
assign	addr1 	= Instr[19:15];
assign	addr2 	= Instr[24:20];
assign	wr_addr = Instr[11:7];
assign  lui_imm = {Instr[31:12],12'd0};


assign	ld_sh	= DM_out >> {Addr_DM[1:0],3'b000};	// offset 0,1,2,3 -> shift 0,8,16,24
assign	lb  	= {{24{ld_sh[7]}} ,ld_sh[7:0]};		// sign extend
assign	lh  	= {{16{ld_sh[15]}},ld_sh[15:0]};	// sign extend
assign	lw  	= DM_out[31:0];
assign	lbu 	= {24'd0,ld_sh[7:0]};				// zero extend
assign	lhu 	= {16'd0,ld_sh[15:0]};				// zero extend
assign	sb  	= {4{Data2[7:0]}};
assign	sh  	= {2{Data2[15:0]}};
assign	sw  	= Data2[31:0];

// -----------------------------------------------------------------------------------
//      Control Signal Code
// -----------------------------------------------------------------------------------
always_comb begin
	Srcsel		=	1'd0;
	Regwrite	=	1'd0;
	RegWB		=	2'd2;
	Auipcsel	=	1'd1;
	BranchSel	=	1'd0;
	JalrSel		=	1'd0;
	Imm			=	32'd0;
	B_Imm		=	32'd0;
	case(OpCode)
	alu: begin       	//Alu
		Srcsel			=	1'd1;
		Regwrite		=	1'd1;
		RegWB			=	2'd2;
		Auipcsel		=	1'd1;
		BranchSel		=	1'd0;
		JalrSel			=	1'd0;
		Imm 			= 	32'd0;
		end
	alui: begin       	//Alui
		Srcsel			=	1'd0;
		Regwrite		=	1'd1;
		RegWB			=	2'd2;
		Auipcsel		=	1'd1;
		BranchSel		=	1'd0;
		JalrSel			=	1'd0;
		Imm 			= 	{{20{Instr[31]}},Instr[31:20]};
		end
	loadw: begin       	//LW
		Srcsel			=	1'd0;
		Regwrite		=	1'd1;
		RegWB			=	2'd3;
		Auipcsel		=	1'd1;
		BranchSel		=	1'd0;
		JalrSel			=	1'd0;
		Imm 			=	{{20{Instr[31]}},Instr[31:20]};
		end
	
	storew: begin       	//SW
		Srcsel			=	1'd0;
		//mWritre         =	4'd15;
		Regwrite		=	1'd0;
		RegWB			=	2'd0;
		Auipcsel		=	1'd1;
		BranchSel		=	1'd0;
		JalrSel			=	1'd0;
		Imm 			= 	{{20{Instr[31]}},Instr[31:25],Instr[11:7]};
		end
	
	branchT: begin      //Branch T
		Srcsel			=	1'd1;
		Regwrite		=	1'd0;
		RegWB			=	2'd0;
		Auipcsel		=	1'd1;
		JalrSel			=	1'd0;
		Imm  			= 	32'd0;
		B_Imm			= 	{{20{Instr[31]}},Instr[7],Instr[30:25],Instr[11:8],1'd0};
		case (func3)
		3'd0: BranchSel = 	(Data1 == Data2);                     // BEQ
		3'd1: BranchSel = 	(Data1 != Data2);                     // BNE
		3'd4: BranchSel = 	($signed(Data1) <  $signed(Data2));   // BLT
		3'd5: BranchSel = 	($signed(Data1) >= $signed(Data2));   // BGE
		3'd6: BranchSel = 	(Data1 <  Data2);                     // BLTU
		3'd7: BranchSel = 	(Data1 >= Data2);                     // BGEU
		default: BranchSel = 1'd0;
		endcase
	end
		
	jal: begin       	//JAl
		Srcsel			=	1'd0;
		Regwrite		=	1'd1;
		RegWB			=	2'd0;
		Auipcsel		=	1'd0;
		BranchSel		=	1'd1;
		JalrSel			=	1'd0;
		Imm  			=	32'd0;
		B_Imm			=	{{12{Instr[31]}},Instr[19:12],Instr[20],Instr[30:21],1'd0};
		end
	
	jalr: begin       	//Jalr
		Srcsel			=	1'd0;
		Regwrite		=	1'd1;
		RegWB			=	2'd0;
		Auipcsel		=	1'd1;
		BranchSel		=	1'd0;
		JalrSel			=	1'd1;
		Imm 			=	{{20{Instr[31]}},Instr[31:20]};
		end

	auipc: begin       	//Auipc
		Srcsel			=	1'd0;
		Regwrite		=	1'd1;
		RegWB			=	2'd2;
		Auipcsel		=	1'd0;
		BranchSel		=	1'd0;
		JalrSel			=	1'd0;
		Imm 			=	{Instr[31:12],12'd0};
		end

	lui: begin       	//Lui
		Srcsel			=	1'd0;
		Regwrite		=	1'd1;
		RegWB			=	2'd1;
		Auipcsel		=	1'd0;
		BranchSel		=	1'd0;
		JalrSel			=	1'd0;
		Imm 			=	32'd0;
		end
	default: ;
	endcase
end

// -----------------------------------------------------------------------------------
//      Load stall (loads take 2 cycles: BRAM read latency)
// -----------------------------------------------------------------------------------
assign stall = (OpCode == loadw) && !ld_wait;

always_ff @(posedge clk) begin
    if (reset) ld_wait <= 1'b0;
    else       ld_wait <= stall;
end



// -----------------------------------------------------------------------------------
//      Program Counter Code
// -----------------------------------------------------------------------------------

always_comb begin																
	case(BranchSel)
	1'd0 : Branch_Mux 	= 32'd4;                                       
	1'd1 : Branch_Mux 	= B_Imm;	 // Imm value
	endcase                                                     
end                                                             
always_comb begin
	case(JalrSel)
	1'd0 : Jalr_mux 	= PC + Branch_Mux;
	1'd1 : Jalr_mux 	= {Alu_out[31:1],1'b0};
	endcase
end
	
//always_ff@(posedge clk)
//    if(reset) PC <= 32'd0;
//    else      PC <= Jalr_mux;

always_ff@(posedge clk)
    if(reset)      PC <= 32'd0;
    else if(stall) PC <= PC;        // hold PC during first cycle of a load
    else           PC <= Jalr_mux;
    
// -----------------------------------------------------------------------------------
//      program memory Instance
// -----------------------------------------------------------------------------------

//assign PM_PC = reset ? 32'd0 : Jalr_mux;
assign PM_PC = reset ? 32'd0 : (stall ? PC : Jalr_mux);
    
//----------------------------------------------------------------------------------------------------
//	Extension mux(Before ALU)
//----------------------------------------------------------------------------------------------------
always_comb begin
	case(Auipcsel)
	1'd0 : ALU_out = PC;
	1'd1 : ALU_out = Data1;
	endcase
end
//----------------------------------------------------------------------------------------------------
//	ALU Block
//----------------------------------------------------------------------------------------------------
logic [RAM_WIDTH-1 :0] 	Block1;		// pass ADD/SUB value based on Func7 (0/1 bit).
logic [RAM_WIDTH-1 :0] 	Block2;		// pass SRL/SRA value based on Func7 (0/1 bit).

always_comb begin
case(Instr[30])						// Instr[30] = func7(msb-1).
1'd0: begin
	case(Srcsel)					// Srcsel used to get Imm/data_out2. O/p (extmux)
	1'd0: begin
		Imm_ext = Imm;
		Block1 =add;
		Block2 =SRL;
		end
	1'd1: begin
		Imm_ext = Data2;
		Block1 =add;
		Block2 =SRL;
		end
	endcase
	end
////////////////////////////////////////
1'b1: begin
	case(Srcsel)
	1'd0: begin
		Imm_ext = Imm;
		Block1 =add;
		Block2 =SRA;
		end
	1'd1: begin
		Imm_ext = Data2;
		Block1 =sub;
		Block2 =SRA;
		end
	endcase
	end
endcase
end
always_comb begin
	add 	= 	ALU_out + Imm_ext;
	sub 	= 	ALU_out - Imm_ext;
	xorr	= 	ALU_out ^ Imm_ext;
	orr	 	= 	ALU_out | Imm_ext;
	andd 	= 	ALU_out & Imm_ext;
	SLL 	= 	ALU_out << Imm_ext[4:0];
	SRL		= 	ALU_out >> Imm_ext[4:0];
	SRA		= 	$signed(ALU_out) >>> Imm_ext[4:0];
	SLT		= 	($signed(ALU_out) < $signed(Imm_ext)) ? 32'd1 : 32'd0;
	SLTU	= 	(ALU_out < Imm_ext) ? 32'd1 : 32'd0;
end

always_comb begin
	if(OpCode == alu || OpCode == alui) begin
		case(func3)
		3'd0 : Alu_out = Block1;
		3'd1 : Alu_out = SLL;
		3'd2 : Alu_out = SLT;
		3'd3 : Alu_out = SLTU;
		3'd4 : Alu_out = xorr;
		3'd5 : Alu_out = Block2;
		3'd6 : Alu_out = orr;
		3'd7 : Alu_out = andd;
		endcase
	end
	else Alu_out = add;
end
//----------------------------------------------------------------------------------------------------
//	Read-Write address in Data Memory
//----------------------------------------------------------------------------------------------------
always_comb begin
	case(OpCode == storew ||OpCode == loadw) 	// use OpCode for store/load.
	1'd0 : Addr_DM = Alu_out;   		// Load value from specific address.
	1'd1 : Addr_DM = add;  				// Store value to specific address.
	endcase
end
//----------------------------------------------------------------------------------------------------
//	Data Memory Instance
//----------------------------------------------------------------------------------------------------

assign addr_bram2 = Addr_DM;
assign str_bram = SI_ext;
assign DM_out= RdData;

//--------------------------------------------------------------------------------------------
//	extension mux 2
//----------------------------------------------------------------------------------------------------
always_comb begin
	case(RegWB)
	2'd0 : RISCV_out = PC + 32'd4;				// Pc + 4 to achive branch and jall/jalr Instr.
	2'd1 : RISCV_out = lui_imm;					// For LUI Instr.
	2'd2 : RISCV_out = Alu_out;					// For ALU result.
	2'd3 : RISCV_out = DM_ext;					// For load value from DM.
	endcase
end

//----------------------------------------------------------------------------------------------------
//	load Instruction mux
//----------------------------------------------------------------------------------------------------

always_comb begin
	case(func3)
	3'd0 : DM_ext =   lb;
	3'd1 : DM_ext =   lh;
	3'd2 : DM_ext =   lw;
	3'd4 : DM_ext =   lbu;
	3'd5 : DM_ext =   lhu;
	default : DM_ext = lw;
	endcase
end
//----------------------------------------------------------------------------------------------------
//	Store Instruction mux 
//----------------------------------------------------------------------------------------------------
always_comb begin
	mWritre = 4'b0000;							// default: koi write nahi
	SI_ext  = sw;
	if(OpCode == storew) begin
		case(func3)
		3'd0 : begin							// SB: address ke hisab se 1 lane
			mWritre = 4'b0001 << Addr_DM[1:0];
			SI_ext  = sb;
			end
		3'd1 : begin							// SH: neeche ya upar wala half
			mWritre = Addr_DM[1] ? 4'b1100 : 4'b0011;
			SI_ext  = sh;
			end
		default : begin							// SW
			mWritre = 4'b1111;
			SI_ext  = sw;
			end
		endcase
	end
end
endmodule