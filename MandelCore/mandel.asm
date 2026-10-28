; ============================================================================
; mandel.asm  -  x64 MASM, scalar SSE2
; ----------------------------------------------------------------------------
; RenderMandelbrotAsm: the assembly twin of RenderMandelbrotCpp (mandel.cpp).
; It must produce BIT-FOR-BIT the same buffer, so it follows the C++ exactly:
;   - same mapping:  step = (xMax - xMin) / (width - 1)
;                    yMax = step * (height - 1) + yMin
;                    cRe  = xMin + i * step      (multiply, never accumulate)
;                    cIm  = yMax - j * step
;   - same escape test: CHECK first (x^2 + y^2 <= 4 and n < maxIter), THEN update
;   - same operation order: xNew = (x^2 - y^2) + cRe,  y = (2x) * y + cIm
;     (no FMA - a fused multiply-add rounds once and would give other results)
;
; Exported through mandel.def (MASM's PUBLIC alone does not export from a DLL).
;
; Windows x64 calling convention for
;   void RenderMandelbrotAsm(int* buffer, int width, int height,
;                            double xMin, double xMax, double yMin, int maxIter)
;   rcx  = buffer      edx = width      r8d = height
;   xmm3 = xMin        (4th slot -> xmm3, the slot number decides the register)
;   [rsp+40] xMax, [rsp+48] yMin, [rsp+56] maxIter   (offsets at entry)
;
; Register use:
;   rdi = write pointer into buffer (moves 4 bytes per pixel = buffer[j*width+i])
;   r12d = width   r13d = height   r14d = maxIter
;   esi = j (row)  ebx = i (column)  eax = n (iteration count)
;   xmm6 = xMin    xmm7 = step      xmm8 = yMax    xmm9 = 4.0
;   xmm10 = cIm    xmm11 = cRe
;   xmm0 = x       xmm1 = y         xmm2 = x^2     xmm3 = y^2    xmm4 = temp
; rbx, rsi, rdi, r12-r14 and xmm6-xmm11 are non-volatile -> saved in the prologue.
; ============================================================================

PUSHES      EQU 6 * 8                   ; rbx, rsi, rdi, r12, r13, r14
LOCALS_SZ   EQU 6 * 16 + 8              ; xmm6-xmm11 save area, +8 keeps rsp 16-aligned
ENTRY_RSP   EQU PUSHES + LOCALS_SZ      ; where the entry rsp is, seen from rsp after the prologue

ARG_XMAX    EQU ENTRY_RSP + 40          ; 5th argument
ARG_YMIN    EQU ENTRY_RSP + 48          ; 6th argument
ARG_MAXITER EQU ENTRY_RSP + 56          ; 7th argument

.code

RenderMandelbrotAsm PROC FRAME
        ; ---- prologue: save non-volatile registers --------------------------
        push    rbx
        .pushreg rbx
        push    rsi
        .pushreg rsi
        push    rdi
        .pushreg rdi
        push    r12
        .pushreg r12
        push    r13
        .pushreg r13
        push    r14
        .pushreg r14
        sub     rsp, LOCALS_SZ
        .allocstack LOCALS_SZ
        movaps  [rsp + 0],  xmm6
        .savexmm128 xmm6,  0
        movaps  [rsp + 16], xmm7
        .savexmm128 xmm7,  16
        movaps  [rsp + 32], xmm8
        .savexmm128 xmm8,  32
        movaps  [rsp + 48], xmm9
        .savexmm128 xmm9,  48
        movaps  [rsp + 64], xmm10
        .savexmm128 xmm10, 64
        movaps  [rsp + 80], xmm11
        .savexmm128 xmm11, 80
        .endprolog

        ; ---- arguments into their working registers -------------------------
        mov     rdi, rcx                    ; buffer
        mov     r12d, edx                   ; width
        mov     r13d, r8d                   ; height
        mov     r14d, DWORD PTR [rsp + ARG_MAXITER]
        movapd  xmm6, xmm3                  ; xMin

        ; ---- step = (xMax - xMin) / (width - 1) -----------------------------
        movsd   xmm7, QWORD PTR [rsp + ARG_XMAX]
        subsd   xmm7, xmm6
        lea     eax, [r12 - 1]              ; width - 1 (upper half of r12 is 0 after mov r12d)
        cvtsi2sd xmm0, eax
        divsd   xmm7, xmm0

        ; ---- yMax = step * (height - 1) + yMin ------------------------------
        lea     eax, [r13 - 1]              ; height - 1
        cvtsi2sd xmm8, eax
        mulsd   xmm8, xmm7
        addsd   xmm8, QWORD PTR [rsp + ARG_YMIN]

        ; ---- escape radius squared ------------------------------------------
        mov     rax, 4010000000000000h      ; 4.0 as an IEEE-754 double
        movq    xmm9, rax

        ; ---- for (j = 0; j < height; j++) -----------------------------------
        xor     esi, esi
RowLoop:
        cmp     esi, r13d
        jge     Done

        ; cIm = yMax - j * step   (once per row)
        cvtsi2sd xmm4, esi
        mulsd   xmm4, xmm7
        movapd  xmm10, xmm8
        subsd   xmm10, xmm4

        ; ---- for (i = 0; i < width; i++) --------------------------------
        xor     ebx, ebx
ColLoop:
        cmp     ebx, r12d
        jge     NextRow

        ; cRe = xMin + i * step
        cvtsi2sd xmm11, ebx
        mulsd   xmm11, xmm7
        addsd   xmm11, xmm6

        ; ---- IterateOnePixel: z = 0, n = 0 ------------------------------
        xorpd   xmm0, xmm0                  ; x = 0
        xorpd   xmm1, xmm1                  ; y = 0
        xor     eax, eax                    ; n = 0
IterLoop:
        movapd  xmm2, xmm0
        mulsd   xmm2, xmm0                  ; x^2
        movapd  xmm3, xmm1
        mulsd   xmm3, xmm1                  ; y^2
        movapd  xmm4, xmm2
        addsd   xmm4, xmm3                  ; x^2 + y^2

        ; continue only while x^2 + y^2 <= 4. Compare 4 against the sum:
        ; CF = 1 when 4 < sum OR the compare is unordered (NaN), which is exactly
        ; "NOT (sum <= 4)" in C++ - so jb leaves the loop in the same cases.
        comisd  xmm9, xmm4
        jb      Escaped
        cmp     eax, r14d                   ; n < maxIter ?
        jge     Escaped

        ; xNew = (x^2 - y^2) + cRe   (kept in xmm2; y below still needs the OLD x)
        subsd   xmm2, xmm3
        addsd   xmm2, xmm11
        ; y = (2 * x) * y + cIm      (x + x is exactly 2 * x)
        addsd   xmm0, xmm0
        mulsd   xmm0, xmm1
        addsd   xmm0, xmm10
        movapd  xmm1, xmm0                  ; y = new y
        movapd  xmm0, xmm2                  ; x = new x
        inc     eax                         ; n++
        jmp     IterLoop

Escaped:
        mov     DWORD PTR [rdi], eax        ; buffer[j * width + i] = n
        add     rdi, 4
        inc     ebx
        jmp     ColLoop

NextRow:
        inc     esi
        jmp     RowLoop

Done:
        ; ---- epilogue: restore in reverse order ------------------------------
        movaps  xmm6,  [rsp + 0]
        movaps  xmm7,  [rsp + 16]
        movaps  xmm8,  [rsp + 32]
        movaps  xmm9,  [rsp + 48]
        movaps  xmm10, [rsp + 64]
        movaps  xmm11, [rsp + 80]
        add     rsp, LOCALS_SZ
        pop     r14
        pop     r13
        pop     r12
        pop     rdi
        pop     rsi
        pop     rbx
        ret
RenderMandelbrotAsm ENDP

END
