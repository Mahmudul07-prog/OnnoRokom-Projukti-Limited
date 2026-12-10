export interface Branch {
  id: string
  code: number
  name: string
  address: string | null
  createdAt: string
}

export interface Course {
  id: string
  name: string
  fee: number
}

export interface Program {
  id: string
  name: string
  courses: Course[]
}

export interface StudentCourse {
  courseId: string
  courseName: string
  fee: number
  discount: number
  payable: number
}

export interface StudentSummary {
  id: string
  name: string
  mobile: string
  branchId: string
  branchName: string
  programId: string
  programName: string
  discountPercent: number
  totalFee: number
  totalDiscount: number
  totalPayable: number
  totalPaid: number
  due: number
  enrolledAt: string
}

export interface ReversalInfo {
  id: string
  reason: string
  reversedAt: string
}

export interface Payment {
  id: string
  studentId: string
  receiptNumber: string
  branchId: string
  branchName: string
  amount: number
  receivedAt: string
  createdAt: string
  reversal: ReversalInfo | null
  studentDueAfter?: number
}

export interface StudentDetail extends StudentSummary {
  courses: StudentCourse[]
  payments: Payment[]
}

export interface Reversal {
  id: string
  paymentId: string
  studentId: string
  receiptNumber: string
  branchId: string
  amount: number
  reason: string
  reversedAt: string
  studentDueAfter: number
}

export interface ReportPayment {
  paymentId: string
  receiptNumber: string
  studentId: string
  studentName: string
  studentMobile: string
  amount: number
  receivedAt: string
}

export interface ReportReversal {
  reversalId: string
  paymentId: string
  receiptNumber: string
  studentId: string
  studentName: string
  amount: number
  reason: string
  reversedAt: string
}

export interface CollectionReport {
  branchId: string
  branchName: string
  date: string
  timeZone: string
  totalCollected: number
  totalReversed: number
  netCollection: number
  paymentCount: number
  reversalCount: number
  payments: ReportPayment[]
  reversals: ReportReversal[]
}

export interface ProgramDue {
  programId: string
  programName: string
  studentCount: number
  totalPayable: number
  totalPaid: number
  totalDue: number
}

export interface BranchDueReport {
  branchId: string
  branchName: string
  studentCount: number
  totalPayable: number
  totalPaid: number
  totalDue: number
  programs: ProgramDue[]
}
